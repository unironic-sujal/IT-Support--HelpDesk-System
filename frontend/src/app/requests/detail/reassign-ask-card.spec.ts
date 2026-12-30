import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { Observable, of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { RequestAction, RequestDetail } from '../../core/api/requests.models';
import { RequestsService } from '../../core/api/requests.service';
import { Notifier } from '../../core/ui/notifier';
import { ReassignAskCard } from './reassign-ask-card';

const asked = (...actions: RequestAction[]) =>
  ({
    id: 12,
    rowVersion: 'AAAAAAAAB9E=',
    actions,
    reassignAsk: {
      askedByName: 'Sam Assignee',
      reason: 'This needs the network team.',
      askedAt: '2026-12-08T15:00:00Z',
    },
  }) as RequestDetail;

function setup(
  request: RequestDetail,
  answer: Observable<RequestDetail> = of({ ...request, reassignAsk: null }),
) {
  const withdrawReassignAsk = vi.fn<RequestsService['withdrawReassignAsk']>(() => answer);
  const success = vi.fn();
  TestBed.configureTestingModule({
    providers: [
      { provide: RequestsService, useValue: { withdrawReassignAsk } },
      { provide: Notifier, useValue: { success } },
    ],
  });
  const fixture = TestBed.createComponent(ReassignAskCard);
  fixture.componentRef.setInput('request', request);
  fixture.detectChanges();
  const find = (id: string) =>
    (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>(`[data-testid="${id}"]`);
  return { fixture, find, withdrawReassignAsk, success };
}

describe('ReassignAskCard', () => {
  it('shows nothing when nobody asks', () => {
    const { find } = setup({ ...asked('Assign'), reassignAsk: null });

    expect(find('reassign-ask-card')).toBeNull();
  });

  it('tells the Admin who asks and why, and offers to reassign it or to leave it', () => {
    const { fixture, find } = setup(asked('Assign', 'DeclineReassignAsk'));
    const chosen = vi.fn();
    const declined = vi.fn();
    fixture.componentInstance.chooseAssignee.subscribe(chosen);
    fixture.componentInstance.decline.subscribe(declined);

    expect(find('reassign-ask-title-text')!.textContent).toContain(
      'Sam Assignee asks to reassign this request',
    );
    expect(find('reassign-ask-reason-text')!.textContent).toBe('This needs the network team.');
    expect(find('reassign-ask-withdraw-btn')).toBeNull();

    find('reassign-ask-choose-btn')!.click();
    find('reassign-ask-decline-btn')!.click();
    expect(chosen).toHaveBeenCalledOnce();
    expect(declined).toHaveBeenCalledOnce();
  });

  it('tells the Assignee it waits for an Admin, and lets them take it back', () => {
    const { fixture, find, withdrawReassignAsk, success } = setup(asked('WithdrawReassignAsk'));
    const done = vi.fn();
    fixture.componentInstance.done.subscribe(done);

    expect(find('reassign-ask-title-text')!.textContent).toContain('You asked for this request');
    expect(find('reassign-ask-card')!.textContent).toContain('until an Admin decides');
    expect(find('reassign-ask-decline-btn')).toBeNull();

    find('reassign-ask-withdraw-btn')!.click();
    expect(withdrawReassignAsk).toHaveBeenCalledWith(12, 'AAAAAAAAB9E=');
    expect(done.mock.calls[0][0].reassignAsk).toBeNull();
    expect(success).toHaveBeenCalledOnce();
  });

  it('shows why it could not be taken back, and asks for the request again when it changed', () => {
    const { fixture, find } = setup(
      asked('WithdrawReassignAsk'),
      throwError(
        () => new HttpErrorResponse({ status: 409, error: { status: 409, detail: 'Reload it.' } }),
      ),
    );
    const stale = vi.fn();
    fixture.componentInstance.stale.subscribe(stale);

    find('reassign-ask-withdraw-btn')!.click();
    fixture.detectChanges();

    expect(find('reassign-ask-error-text')!.textContent).toContain('Reload it.');
    expect(stale).toHaveBeenCalledOnce();
    expect((find('reassign-ask-withdraw-btn') as HTMLButtonElement).disabled).toBe(false);
  });
});
