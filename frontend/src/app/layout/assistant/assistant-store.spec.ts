import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Observable, Subject, of, throwError } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AiFeatures, AssistantAnswer, AssistantMessage } from '../../core/api/ai.models';
import { AiService } from '../../core/api/ai.service';
import { AuthUser } from '../../core/auth/auth.models';
import { AuthService } from '../../core/auth/auth.service';
import {
  ASSISTANT_CONTEXT_MESSAGES,
  ASSISTANT_KEPT_LINES,
  ASSISTANT_MAX_LENGTH,
  ASSISTANT_STORAGE_PREFIX,
  AssistantStore,
} from './assistant-store';

const sam: AuthUser = { id: 7, email: 'sam@helpdesk.local', fullName: 'Sam Assignee', role: 'Assignee' };
const neha: AuthUser = { id: 8, email: 'neha@helpdesk.local', fullName: 'Neha Assignee', role: 'Assignee' };

const answer = (over: Partial<AssistantAnswer> = {}): AssistantAnswer => ({
  text: 'Start with IT-000101.',
  requests: [{ id: 5, reference: 'IT-000101', title: 'Mail is down', status: 'In Progress', priority: 'High', sla: 'Overdue', dueText: 'overdue by 2h' }],
  source: 'basic',
  label: 'Basic answer',
  onTopic: true,
  ...over,
});

const httpError = (status: number) => new HttpErrorResponse({ status, error: { status, title: 'x', detail: 'x' } });

function create(
  assistant: (messages: AssistantMessage[], offset: number) => Observable<AssistantAnswer>,
  features: () => Observable<AiFeatures> = () => of({ intake: true, assigneeSuggestion: true, workbench: true, digest: true, assistant: true }),
  user: AuthUser | null = sam,
) {
  const ask = vi.fn(assistant);
  const check = vi.fn(features);
  const current = signal<AuthUser | null>(user);
  TestBed.configureTestingModule({
    providers: [
      { provide: AiService, useValue: { assistant: ask, features: check } },
      { provide: AuthService, useValue: { user: current } },
    ],
  });
  const store = TestBed.inject(AssistantStore);
  TestBed.tick();
  return { store, ask, check, current };
}

describe('AssistantStore', () => {
  beforeEach(() => sessionStorage.clear());
  afterEach(() => sessionStorage.clear());

  it('sends the question with the chat so far and the time zone, and adds the answer with its cards', () => {
    const { store, ask } = create(() => of(answer()));

    store.ask('  What needs my first attention?  ');

    expect(ask).toHaveBeenCalledTimes(1);
    const [messages, offset] = ask.mock.calls[0];
    expect(messages).toEqual([{ fromUser: true, text: 'What needs my first attention?' }]);
    expect(offset).toBe(-new Date().getTimezoneOffset());
    expect(store.lines().map((line) => [line.fromUser, line.text])).toEqual([
      [true, 'What needs my first attention?'],
      [false, 'Start with IT-000101.'],
    ]);
    expect(store.lines()[1].requests?.[0].reference).toBe('IT-000101');
    expect(store.lines()[1].label).toBe('Basic answer');
    expect(store.thinking()).toBe(false);
  });

  it('sends only the last ten lines and only their words, never the cards', () => {
    const { store, ask } = create(() => of(answer()));
    for (let index = 1; index <= 8; index++) {
      store.ask(`question ${index}`);
    }

    const [messages] = ask.mock.calls[7];
    expect(messages.length).toBe(ASSISTANT_CONTEXT_MESSAGES);
    expect(messages.at(-1)).toEqual({ fromUser: true, text: 'question 8' });
    expect(Object.keys(messages[1]).sort()).toEqual(['fromUser', 'text']);
  });

  it('ignores an empty question and a question asked while one is being answered, and cuts a long one', () => {
    const pending = new Subject<AssistantAnswer>();
    const { store, ask } = create(() => pending);

    store.ask('   ');
    expect(ask).not.toHaveBeenCalled();

    store.ask('x'.repeat(ASSISTANT_MAX_LENGTH + 50));
    expect(store.thinking()).toBe(true);
    expect(store.lines()[0].text.length).toBe(ASSISTANT_MAX_LENGTH);

    store.ask('another one');
    expect(ask).toHaveBeenCalledTimes(1);

    pending.next(answer());
    pending.complete();
    expect(store.thinking()).toBe(false);
  });

  it('keeps the question and offers to try again when the answer fails, and says when the person asked too fast', () => {
    let status = 500;
    const { store, ask } = create(() => throwError(() => httpError(status)));

    store.ask('What is overdue?');
    expect(store.failure()).toBe('failed');
    expect(store.lines().length).toBe(1);

    status = 429;
    store.retry();
    expect(ask).toHaveBeenCalledTimes(2);
    expect(store.failure()).toBe('busy');
  });

  it('retries with the same chat and goes on after a failure', () => {
    let fail = true;
    const { store, ask } = create(() => (fail ? throwError(() => httpError(500)) : of(answer())));

    store.ask('What is overdue?');
    fail = false;
    store.retry();

    expect(ask).toHaveBeenCalledTimes(2);
    expect(ask.mock.calls[1][0]).toEqual([{ fromUser: true, text: 'What is overdue?' }]);
    expect(store.failure()).toBeNull();
    expect(store.lines().length).toBe(2);
  });

  it('does not retry when the last line is an answer', () => {
    const { store, ask } = create(() => of(answer()));
    store.ask('Hello');

    store.retry();

    expect(ask).toHaveBeenCalledTimes(1);
  });

  it('is switched off for good when the server says it is not available', () => {
    const { store } = create(() => throwError(() => httpError(404)));
    store.checkAvailable();
    expect(store.enabled()).toBe(true);

    store.ask('hello');

    expect(store.enabled()).toBe(false);
    expect(store.failure()).toBeNull();
  });

  it('asks the server once whether the assistant is on and hides it when that cannot be known', () => {
    const on = create(() => of(answer()));
    on.store.checkAvailable();
    on.store.checkAvailable();
    expect(on.check).toHaveBeenCalledTimes(1);
    expect(on.store.enabled()).toBe(true);
  });

  it('hides the assistant when the features cannot be read', () => {
    const { store } = create(() => of(answer()), () => throwError(() => httpError(500)));

    store.checkAvailable();

    expect(store.enabled()).toBe(false);
  });

  it('starts a new chat on request and forgets the old one', () => {
    const { store } = create(() => of(answer()));
    store.ask('hello');

    store.reset();

    expect(store.lines()).toEqual([]);
    expect(store.failure()).toBeNull();
  });

  it('keeps the chat for the session under the persons id and brings it back after a reload', () => {
    const first = create(() => of(answer()));
    first.store.ask('What needs my first attention?');
    first.store.toggle();
    TestBed.tick();

    const saved = JSON.parse(sessionStorage.getItem(ASSISTANT_STORAGE_PREFIX + sam.id) ?? 'null');
    expect(saved.open).toBe(true);
    expect(saved.lines.length).toBe(2);

    TestBed.resetTestingModule();
    const second = create(() => of(answer()));

    expect(second.store.open()).toBe(true);
    expect(second.store.lines().map((line) => line.text)).toEqual(['What needs my first attention?', 'Start with IT-000101.']);
  });

  it('keeps at most forty lines', () => {
    const { store } = create(() => of(answer()));
    for (let index = 0; index < 30; index++) {
      store.ask(`question ${index}`);
    }

    expect(store.lines().length).toBe(ASSISTANT_KEPT_LINES);
    expect(store.lines().at(-2)?.text).toBe('question 29');
  });

  it('forgets the chat when the person signs out and never shows it to the next person', () => {
    const { store, current } = create(() => of(answer()));
    store.ask('A private question');
    TestBed.tick();
    expect(sessionStorage.getItem(ASSISTANT_STORAGE_PREFIX + sam.id)).not.toBeNull();

    current.set(null);
    TestBed.tick();
    expect(store.lines()).toEqual([]);
    expect(sessionStorage.getItem(ASSISTANT_STORAGE_PREFIX + sam.id)).toBeNull();

    current.set(neha);
    TestBed.tick();
    expect(store.lines()).toEqual([]);
    expect(store.enabled()).toBeNull();
  });

  it('drops an answer that arrives after the person has signed out', () => {
    const pending = new Subject<AssistantAnswer>();
    const { store, current } = create(() => pending);
    store.ask('hello');

    current.set(null);
    TestBed.tick();
    pending.next(answer());
    pending.complete();

    expect(store.lines()).toEqual([]);
    expect(store.thinking()).toBe(false);
  });
});
