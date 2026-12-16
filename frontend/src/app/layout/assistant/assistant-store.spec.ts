import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Observable, Subject, of, throwError } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  AdminAttentionItem,
  AiFeatures,
  AssistantAnswer,
  AssistantMessage,
} from '../../core/api/ai.models';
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

const sam: AuthUser = {
  id: 7,
  email: 'sam@helpdesk.local',
  fullName: 'Sam Assignee',
  role: 'Assignee',
};
const ravi: AuthUser = {
  id: 3,
  email: 'ravi@helpdesk.local',
  fullName: 'Ravi Requester',
  role: 'Requester',
};
const asha: AuthUser = {
  id: 1,
  email: 'asha@helpdesk.local',
  fullName: 'Asha Admin',
  role: 'Admin',
};
const neha: AuthUser = {
  id: 8,
  email: 'neha@helpdesk.local',
  fullName: 'Neha Assignee',
  role: 'Assignee',
};

const answer = (over: Partial<AssistantAnswer> = {}): AssistantAnswer => ({
  text: 'Start with IT-000101.',
  requests: [
    {
      id: 5,
      reference: 'IT-000101',
      title: 'Mail is down',
      status: 'In Progress',
      priority: 'High',
      sla: 'Overdue',
      dueText: 'overdue by 2h',
    },
  ],
  source: 'basic',
  label: 'Basic answer',
  onTopic: true,
  ...over,
});

const httpError = (status: number) =>
  new HttpErrorResponse({ status, error: { status, title: 'x', detail: 'x' } });

function create(
  assistant: (messages: AssistantMessage[], offset: number) => Observable<AssistantAnswer>,
  features: () => Observable<AiFeatures> = () =>
    of({
      intake: true,
      assigneeSuggestion: true,
      workbench: true,
      digest: true,
      assistant: true,
      requesterAssistant: true,
      adminAssistant: true,
    }),
  user: AuthUser | null = sam,
  attention: () => Observable<AdminAttentionItem[]> = () => of([]),
) {
  const ask = vi.fn(assistant);
  const askRequester = vi.fn(assistant);
  const askAdmin = vi.fn(assistant);
  const readAttention = vi.fn(attention);
  const check = vi.fn(features);
  const current = signal<AuthUser | null>(user);
  TestBed.configureTestingModule({
    providers: [
      {
        provide: AiService,
        useValue: {
          assistant: ask,
          requesterAssistant: askRequester,
          adminAssistant: askAdmin,
          adminAttention: readAttention,
          features: check,
        },
      },
      { provide: AuthService, useValue: { user: current } },
    ],
  });
  const store = TestBed.inject(AssistantStore);
  TestBed.tick();
  return { store, ask, askRequester, askAdmin, readAttention, check, current };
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
    const { store } = create(
      () => of(answer()),
      () => throwError(() => httpError(500)),
    );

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
    expect(second.store.lines().map((line) => line.text)).toEqual([
      'What needs my first attention?',
      'Start with IT-000101.',
    ]);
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

  describe('for a Requester', () => {
    it('asks the Requester assistant and keeps the Assignee one out of it', () => {
      const { store, ask, askRequester } = create(() => of(answer()), undefined, ravi);

      store.ask('Do I need to do anything?');

      expect(askRequester).toHaveBeenCalledTimes(1);
      expect(askRequester.mock.calls[0][0]).toEqual([
        { fromUser: true, text: 'Do I need to do anything?' },
      ]);
      expect(ask).not.toHaveBeenCalled();
      expect(store.lines().length).toBe(2);
    });

    it('reads the Requester switch, not the Assignee one', () => {
      const flags = (assistant: boolean, requesterAssistant: boolean) => () =>
        of({
          intake: true,
          assigneeSuggestion: true,
          workbench: true,
          digest: true,
          assistant,
          requesterAssistant,
          adminAssistant: false,
        });

      const requesterOnly = create(() => of(answer()), flags(false, true), ravi);
      requesterOnly.store.checkAvailable();
      expect(requesterOnly.store.enabled()).toBe(true);
    });

    it('keeps the offer of the New request page on the answer and brings it back after a reload', () => {
      const offer = answer({
        text: 'Use the button below.',
        requests: [],
        suggestNewRequest: true,
      });
      const { store } = create(() => of(offer), undefined, ravi);

      store.ask('my pc is not working');

      expect(store.lines().at(-1)?.suggestNewRequest).toBe(true);
      TestBed.tick();

      TestBed.resetTestingModule();
      const next = create(() => of(answer()), undefined, ravi);
      expect(next.store.lines().at(-1)?.suggestNewRequest).toBe(true);
    });

    it('offers the New request page for no answer that does not say so', () => {
      const { store } = create(() => of(answer()), undefined, ravi);

      store.ask('what is the status of my requests?');

      expect(store.lines().at(-1)?.suggestNewRequest).toBe(false);
    });

    it('is off for a Requester when only the Assignee assistant is on', () => {
      const { store } = create(
        () => of(answer()),
        () =>
          of({
            intake: true,
            assigneeSuggestion: true,
            workbench: true,
            digest: true,
            assistant: true,
            requesterAssistant: false,
            adminAssistant: false,
          }),
        ravi,
      );

      store.checkAvailable();

      expect(store.enabled()).toBe(false);
    });
  });

  describe('for an Admin', () => {
    const item = (over: Partial<AdminAttentionItem> = {}): AdminAttentionItem => ({
      severity: 'high',
      text: '18 requests are overdue.',
      link: { label: 'All Requests: Overdue', path: '/admin/requests', query: { view: 'Overdue' } },
      ...over,
    });
    const flags =
      (assistant: boolean, requesterAssistant: boolean, adminAssistant: boolean) => () =>
        of({
          intake: true,
          assigneeSuggestion: true,
          workbench: true,
          digest: true,
          assistant,
          requesterAssistant,
          adminAssistant,
        });

    it('asks the Admin assistant and keeps the other two out of it', () => {
      const { store, ask, askRequester, askAdmin } = create(() => of(answer()), undefined, asha);

      store.ask('Who has the most overdue requests?');

      expect(askAdmin).toHaveBeenCalledTimes(1);
      expect(askAdmin.mock.calls[0][0]).toEqual([
        { fromUser: true, text: 'Who has the most overdue requests?' },
      ]);
      expect(askAdmin.mock.calls[0][1]).toBe(-new Date().getTimezoneOffset());
      expect(ask).not.toHaveBeenCalled();
      expect(askRequester).not.toHaveBeenCalled();
      expect(store.lines().length).toBe(2);
    });

    it('reads the Admin switch and nothing else', () => {
      const adminOnly = create(() => of(answer()), flags(false, false, true), asha);
      adminOnly.store.checkAvailable();
      expect(adminOnly.store.enabled()).toBe(true);

      TestBed.resetTestingModule();
      const others = create(() => of(answer()), flags(true, true, false), asha);
      others.store.checkAvailable();
      expect(others.store.enabled()).toBe(false);
    });

    it('keeps the screens and what was looked at on the answer, and brings them back after a reload', () => {
      const links = [{ label: 'Users: locked', path: '/admin/users', query: { status: 'locked' } }];
      const { store } = create(
        () => of(answer({ links, checked: ['users: state locked'] })),
        undefined,
        asha,
      );

      store.ask('Who is locked out?');

      expect(store.lines().at(-1)?.links).toEqual(links);
      expect(store.lines().at(-1)?.checked).toEqual(['users: state locked']);
      TestBed.tick();

      TestBed.resetTestingModule();
      const next = create(() => of(answer()), undefined, asha);
      expect(next.store.lines().at(-1)?.links).toEqual(links);
      expect(next.store.lines().at(-1)?.checked).toEqual(['users: state locked']);
    });

    it('has no screens and nothing looked at on an answer that sends none', () => {
      const { store } = create(() => of(answer()), undefined, asha);

      store.ask('hello');

      expect(store.lines().at(-1)?.links).toEqual([]);
      expect(store.lines().at(-1)?.checked).toEqual([]);
    });

    it('loads what needs attention with the time zone, and loads it again when asked again', () => {
      let items = [item()];
      const { store, readAttention } = create(
        () => of(answer()),
        undefined,
        asha,
        () => of(items),
      );
      store.checkAvailable();

      store.loadAttention();
      expect(readAttention).toHaveBeenCalledWith(-new Date().getTimezoneOffset());
      expect(store.attention()).toEqual(items);

      items = [item({ text: 'Nothing else.' })];
      store.loadAttention();
      expect(store.attention()?.[0].text).toBe('Nothing else.');
      expect(store.attentionFailed()).toBe(false);
    });

    it('does not load it for an Assignee, a Requester or while the assistant is off', () => {
      const assignee = create(() => of(answer()), undefined, sam);
      assignee.store.checkAvailable();
      assignee.store.loadAttention();
      expect(assignee.readAttention).not.toHaveBeenCalled();

      TestBed.resetTestingModule();
      const off = create(() => of(answer()), flags(true, true, false), asha);
      off.store.checkAvailable();
      off.store.loadAttention();
      expect(off.readAttention).not.toHaveBeenCalled();
    });

    it('says the list could not be loaded when it fails, and still lets the Admin ask', () => {
      const { store } = create(
        () => of(answer()),
        undefined,
        asha,
        () => throwError(() => httpError(500)),
      );
      store.checkAvailable();

      store.loadAttention();

      expect(store.attention()).toBeNull();
      expect(store.attentionFailed()).toBe(true);
      store.ask('what needs my attention?');
      expect(store.lines().length).toBe(2);
    });

    it('drops a list that arrives after the Admin has signed out', () => {
      const pending = new Subject<AdminAttentionItem[]>();
      const { store, current } = create(
        () => of(answer()),
        undefined,
        asha,
        () => pending,
      );
      store.checkAvailable();
      store.loadAttention();

      current.set(null);
      TestBed.tick();
      pending.next([item()]);

      expect(store.attention()).toBeNull();
    });
  });
});
