import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, Subject, of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { CatchUpSummary } from '../../core/api/ai.models';
import { AiService } from '../../core/api/ai.service';
import { CatchUpCard } from './catch-up-card';

const summary = (over: Partial<CatchUpSummary> = {}): CatchUpSummary => ({
  lines: [
    'The dock stopped working.',
    'Support asked for the asset tag.',
    'Waiting on the requester.',
  ],
  messageCount: 5,
  source: 'basic',
  label: 'Basic summary',
  interactionId: 7,
  ...over,
});

const httpError = (status: number) =>
  new HttpErrorResponse({ status, error: { status, title: 'x', detail: 'x' } });

function setup(catchUp: () => Observable<CatchUpSummary> = () => of(summary())) {
  const call = vi.fn(catchUp);
  TestBed.configureTestingModule({
    providers: [{ provide: AiService, useValue: { catchUp: call } }],
  });
  const fixture: ComponentFixture<CatchUpCard> = TestBed.createComponent(CatchUpCard);
  fixture.componentRef.setInput('requestId', 12);
  fixture.componentRef.setInput('messageCount', 5);
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  const byId = (id: string) => element.querySelector<HTMLElement>(`[data-testid="${id}"]`);
  const all = (id: string) =>
    Array.from(element.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`));
  const settle = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  const ask = async () => {
    byId('catch-up-btn')!.click();
    await settle();
  };
  return { fixture, call, byId, all, settle, ask };
}

describe('CatchUpCard', () => {
  it('shows nothing until it is asked', () => {
    const { byId, call } = setup();
    expect(byId('catch-up-summary')).toBeNull();
    expect(byId('catch-up-btn')!.textContent).toContain('Catch me up');
    expect(call).not.toHaveBeenCalled();
  });

  it('shows the lines, the label and how many messages they are based on', async () => {
    const { byId, all, call, ask } = setup();
    await ask();

    expect(call).toHaveBeenCalledWith(12);
    expect(all('catch-up-line-text').map((line) => line.textContent!.trim())).toEqual([
      'The dock stopped working.',
      'Support asked for the asset tag.',
      'Waiting on the requester.',
    ]);
    expect(byId('catch-up-label-text')!.textContent).toContain('Basic summary');
    expect(byId('catch-up-basis-text')!.textContent).toContain('the last 5 messages');
    expect(byId('catch-up-btn')!.textContent).toContain('Catch me up again');
  });

  it('says "the message" when it is based on one', async () => {
    const { byId, ask } = setup(() => of(summary({ messageCount: 1 })));
    await ask();
    expect(byId('catch-up-basis-text')!.textContent!.trim()).toBe('Based on the message');
  });

  it('can be hidden', async () => {
    const { byId, ask, settle } = setup();
    await ask();
    byId('catch-up-dismiss-btn')!.click();
    await settle();
    expect(byId('catch-up-summary')).toBeNull();
  });

  it('is thrown away when the conversation gets a new message', async () => {
    const { fixture, byId, ask, settle } = setup();
    await ask();
    expect(byId('catch-up-summary')).not.toBeNull();

    fixture.componentRef.setInput('messageCount', 6);
    await settle();
    expect(byId('catch-up-summary')).toBeNull();
  });

  it('is thrown away when another request is shown', async () => {
    const { fixture, byId, ask, settle } = setup();
    await ask();

    fixture.componentRef.setInput('requestId', 13);
    await settle();
    expect(byId('catch-up-summary')).toBeNull();
  });

  it('is thrown away when the request itself changes, such as its status', async () => {
    const { fixture, byId, ask, settle } = setup();
    await ask();

    fixture.componentRef.setInput('version', 'AAAAAAAAB9I=');
    await settle();
    expect(byId('catch-up-summary')).toBeNull();
  });

  it('drops an answer that arrives after the conversation has moved on', async () => {
    const pending = new Subject<CatchUpSummary>();
    const { fixture, byId, settle } = setup(() => pending);
    byId('catch-up-btn')!.click();
    await settle();

    fixture.componentRef.setInput('messageCount', 6);
    await settle();
    pending.next(summary());
    await settle();

    expect(byId('catch-up-summary')).toBeNull();
    expect(byId('catch-up-btn')!.hasAttribute('disabled')).toBe(false);
  });

  it('cannot be asked twice while it is working', async () => {
    const pending = new Subject<CatchUpSummary>();
    const { byId, call, settle } = setup(() => pending);
    byId('catch-up-btn')!.click();
    await settle();
    expect(byId('catch-up-btn')!.hasAttribute('disabled')).toBe(true);
    expect(byId('catch-up-btn')!.textContent).toContain('Reading the conversation');

    byId('catch-up-btn')!.click();
    expect(call).toHaveBeenCalledTimes(1);

    pending.next(summary());
    pending.complete();
    await settle();
    expect(byId('catch-up-summary')).not.toBeNull();
    expect(byId('catch-up-btn')!.hasAttribute('disabled')).toBe(false);
  });

  it.each([
    [429, 'many times'],
    [404, 'not available'],
    [409, 'not available'],
    [500, 'could not be made'],
  ])('says so when the answer is %i', async (status, text) => {
    const { byId, ask } = setup(() => throwError(() => httpError(status)));
    await ask();
    expect(byId('catch-up-note-text')!.textContent).toContain(text);
    expect(byId('catch-up-summary')).toBeNull();
  });

  it('removes an old note when it asks again', async () => {
    let fail = true;
    const { byId, ask } = setup(() => (fail ? throwError(() => httpError(500)) : of(summary())));
    await ask();
    expect(byId('catch-up-note-text')).not.toBeNull();

    fail = false;
    await ask();
    expect(byId('catch-up-note-text')).toBeNull();
    expect(byId('catch-up-summary')).not.toBeNull();
  });
});
