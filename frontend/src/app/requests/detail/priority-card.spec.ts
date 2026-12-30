import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, Subject, of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { AiFeatures, PrioritySuggestion } from '../../core/api/ai.models';
import { AiService } from '../../core/api/ai.service';
import { RequestDetail } from '../../core/api/requests.models';
import { RequestsService } from '../../core/api/requests.service';
import { Notifier } from '../../core/ui/notifier';
import { PriorityCard } from './priority-card';

const request: RequestDetail = {
  id: 12,
  reference: 'IT-000012',
  title: 'Docking station is not detected',
  description: 'The dock stopped working.',
  category: 'Hardware',
  subCategory: 'Hardware',
  priority: 'Medium',
  status: 'New',
  holdReason: null,
  requesterName: 'Ravi Requester',
  assigneeName: 'Sam Assignee',
  assetTag: null,
  deviceType: null,
  targetSystem: null,
  vpnStartDate: null,
  vpnDurationMonths: null,
  vpnReason: null,
  vpnExpiryDate: null,
  approval: null,
  slaTargetMinutes: 1440,
  createdAt: '2026-12-08T14:30:00Z',
  updatedAt: '2026-12-08T16:30:00Z',
  resolvedAt: null,
  minimumPriority: 'Low',
  reopenCount: 0,
  requesterReplied: false,
  reassignAsk: null,
  sla: {
    state: 'OnTrack',
    dueAt: null,
    targetMinutes: 1440,
    usedMinutes: 0,
    remainingMinutes: 1440,
  },
  actions: ['ChangePriority'],
  priorityOptions: [
    { priority: 'Critical', slaTargetMinutes: 240 },
    { priority: 'High', slaTargetMinutes: 480 },
    { priority: 'Low', slaTargetMinutes: 4320 },
  ],
  assigneeOptions: [],
  rating: null,
  rowVersion: 'AAAAAAAAB9E=',
};

const suggestion = (over: Partial<PrioritySuggestion> = {}): PrioritySuggestion => ({
  current: 'Medium',
  recommended: 'High',
  reasons: ['Hardware requests start at Medium priority.', 'The request says the work is blocked.'],
  source: 'basic',
  label: 'Basic suggestion',
  interactionId: 41,
  note: null,
  ...over,
});

const httpError = (status: number) =>
  new HttpErrorResponse({ status, error: { status, title: 'x', detail: 'x' } });

function setup(
  options: {
    features?: Observable<AiFeatures>;
    suggestion?: () => Observable<PrioritySuggestion>;
    detail?: RequestDetail;
  } = {},
) {
  const changePriority = vi.fn(() => of({ ...request, priority: 'High' as const }));
  const prioritySuggestion = vi.fn(options.suggestion ?? (() => of(suggestion())));
  const success = vi.fn();
  TestBed.configureTestingModule({
    providers: [
      { provide: RequestsService, useValue: { changePriority } },
      {
        provide: AiService,
        useValue: {
          features: () =>
            options.features ?? of({ intake: true, assigneeSuggestion: true, workbench: true, digest: true, assistant: false, requesterAssistant: false, adminAssistant: false }),
          prioritySuggestion,
        },
      },
      { provide: Notifier, useValue: { success } },
    ],
  });
  const fixture: ComponentFixture<PriorityCard> = TestBed.createComponent(PriorityCard);
  fixture.componentRef.setInput('request', options.detail ?? request);
  const done = vi.fn();
  fixture.componentInstance.done.subscribe(done);
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  const byId = (id: string) => element.querySelector<HTMLElement>(`[data-testid="${id}"]`);
  const settle = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  const select = () => byId('priority-select') as HTMLSelectElement;
  const reason = () => byId('priority-reason-input') as HTMLInputElement;
  const suggest = async () => {
    byId('priority-suggest-btn')!.click();
    await settle();
  };
  const submit = async () => {
    byId('priority-update-btn')!.click();
    await settle();
  };
  const type = async (value: string) => {
    reason().value = value;
    reason().dispatchEvent(new Event('input'));
    await settle();
  };
  return {
    fixture,
    element,
    byId,
    settle,
    select,
    reason,
    suggest,
    submit,
    type,
    changePriority,
    prioritySuggestion,
    done,
  };
}

describe('PriorityCard suggestion', () => {
  it('offers the suggestion only when the feature is on', () => {
    const on = setup();
    expect(on.byId('priority-suggest-btn')).not.toBeNull();
    TestBed.resetTestingModule();

    const off = setup({
      features: of({ intake: true, assigneeSuggestion: true, workbench: false, digest: false, assistant: false, requesterAssistant: false, adminAssistant: false }),
    });
    expect(off.byId('priority-suggestion-area')).toBeNull();
    expect(off.byId('priority-select')).not.toBeNull();
    TestBed.resetTestingModule();

    const unknown = setup({ features: throwError(() => httpError(500)) });
    expect(unknown.byId('priority-suggestion-area')).toBeNull();
  });

  it('asks only when pressed, then shows the priority, the reasons and where it came from', async () => {
    const { byId, element, suggest, prioritySuggestion } = setup();
    expect(prioritySuggestion).not.toHaveBeenCalled();

    await suggest();

    expect(prioritySuggestion).toHaveBeenCalledWith(12);
    expect(byId('priority-suggestion-priority-text')?.textContent?.trim()).toBe('High');
    expect(byId('priority-suggestion-label-text')?.textContent?.trim()).toBe('Basic suggestion');
    const reasons = Array.from(
      element.querySelectorAll('[data-testid="priority-suggestion-reason-text"]'),
    ).map((item) => item.textContent?.trim());
    expect(reasons).toEqual([
      'Hardware requests start at Medium priority.',
      'The request says the work is blocked.',
    ]);
    expect(byId('priority-suggest-btn')?.textContent).toContain('Suggest again');
  });

  it('fills in the choice and a reason only when asked, never changing the priority on its own', async () => {
    const { select, reason, byId, suggest, settle, changePriority } = setup();
    await suggest();
    expect(select().value).toBe('Critical');
    expect(reason().value).toBe('');

    byId('priority-suggestion-use-btn')!.click();
    await settle();

    expect(select().value).toBe('High');
    expect(reason().value).toBe('The request says the work is blocked.');
    expect(changePriority).not.toHaveBeenCalled();
  });

  it('keeps a reason the person already wrote', async () => {
    const { reason, byId, suggest, settle, type } = setup();
    await type('Customer is waiting.');
    await suggest();

    byId('priority-suggestion-use-btn')!.click();
    await settle();

    expect(reason().value).toBe('Customer is waiting.');
  });

  it('says so when nothing suggests a change, and offers nothing to use', async () => {
    const { byId, suggest } = setup({
      suggestion: () =>
        of(
          suggestion({
            recommended: null,
            reasons: [],
            source: null,
            label: null,
            interactionId: null,
            note: 'Nothing in the request suggests a different priority.',
          }),
        ),
    });

    await suggest();

    expect(byId('priority-suggestion-note-text')?.textContent).toContain(
      'Nothing in the request suggests a different priority.',
    );
    expect(byId('priority-suggestion')).toBeNull();
    expect(byId('priority-suggestion-use-btn')).toBeNull();
  });

  it('does not offer a priority the request cannot take any more', async () => {
    const { byId, suggest } = setup({
      suggestion: () => of(suggestion({ recommended: 'Medium' })),
    });

    await suggest();

    expect(byId('priority-suggestion-use-btn')).toBeNull();
    expect(byId('priority-suggestion-unavailable-text')).not.toBeNull();
  });

  it('counts the suggestion as used only when the recommended priority is the one saved', async () => {
    const followed = setup();
    await followed.suggest();
    followed.byId('priority-suggestion-use-btn')!.click();
    await followed.settle();
    await followed.submit();
    expect(followed.changePriority).toHaveBeenCalledWith(12, {
      priority: 'High',
      reason: 'The request says the work is blocked.',
      rowVersion: 'AAAAAAAAB9E=',
      suggestionInteractionId: 41,
    });
    TestBed.resetTestingModule();

    const other = setup();
    await other.suggest();
    await other.type('Because I say so.');
    await other.submit();
    expect(other.changePriority).toHaveBeenCalledWith(12, {
      priority: 'Critical',
      reason: 'Because I say so.',
      rowVersion: 'AAAAAAAAB9E=',
    });
  });

  it('sends no suggestion id when nobody asked for one', async () => {
    const { changePriority, type, submit } = setup();
    await type('Needs it today.');

    await submit();

    expect(changePriority).toHaveBeenCalledWith(12, {
      priority: 'Critical',
      reason: 'Needs it today.',
      rowVersion: 'AAAAAAAAB9E=',
    });
  });

  it('drops a suggestion that arrives after the request has changed', async () => {
    const pending = new Subject<PrioritySuggestion>();
    const { byId, fixture, settle } = setup({ suggestion: () => pending });
    byId('priority-suggest-btn')!.click();
    fixture.componentRef.setInput('request', { ...request, rowVersion: 'AAAAAAAAB9F=' });
    await settle();
    pending.next(suggestion());
    await settle();

    expect(byId('priority-suggestion')).toBeNull();
    expect((byId('priority-suggest-btn') as HTMLButtonElement).disabled).toBe(false);
  });

  it('forgets the suggestion after a save and when the request changes', async () => {
    const { byId, fixture, suggest, type, submit, settle } = setup();
    await suggest();
    await type('Done.');
    await submit();
    expect(byId('priority-suggestion')).toBeNull();

    await suggest();
    expect(byId('priority-suggestion')).not.toBeNull();
    fixture.componentRef.setInput('request', { ...request, rowVersion: 'AAAAAAAAB9F=' });
    await settle();
    expect(byId('priority-suggestion')).toBeNull();
  });

  it.each([
    [429, 'many times'],
    [404, 'not available'],
    [409, 'not available'],
    [500, 'could not be made'],
  ])('explains a %i without blocking the form', async (status, text) => {
    const { byId, suggest, select } = setup({
      suggestion: () => throwError(() => httpError(status)),
    });

    await suggest();

    expect(byId('priority-suggestion-note-text')?.textContent).toContain(text);
    expect(byId('priority-suggestion')).toBeNull();
    expect(select().disabled).toBe(false);
  });

  it('ignores a second press while the first is still running', async () => {
    const { byId, prioritySuggestion } = setup({
      suggestion: () => new Observable<PrioritySuggestion>(() => undefined),
    });

    byId('priority-suggest-btn')!.click();
    byId('priority-suggest-btn')!.click();

    expect(prioritySuggestion).toHaveBeenCalledTimes(1);
  });
});
