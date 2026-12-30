import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, Subject, of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { AiFeatures, AssigneeSuggestion, AssigneeSuggestions } from '../../core/api/ai.models';
import { AiService } from '../../core/api/ai.service';
import { RequestDetail } from '../../core/api/requests.models';
import { RequestsService } from '../../core/api/requests.service';
import { Notifier } from '../../core/ui/notifier';
import { AssignCard } from './assign-card';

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
  assigneeName: null,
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
  actions: ['Assign'],
  priorityOptions: [],
  assigneeOptions: [
    { id: 5, fullName: 'Sam Assignee', openRequests: 4, isAvailable: true, isCurrent: false },
    { id: 6, fullName: 'Neha Assignee', openRequests: 1, isAvailable: true, isCurrent: false },
  ],
  rating: null,
  rowVersion: 'AAAAAAAAB9E=',
};

const candidate = (over: Partial<AssigneeSuggestion>): AssigneeSuggestion => ({
  assigneeId: 6,
  fullName: 'Neha Assignee',
  rank: 1,
  isRecommended: true,
  isCurrent: false,
  isAvailable: true,
  linkedToSubCategory: true,
  openRequests: 1,
  overdueRequests: 0,
  resolvedSimilar: 14,
  ratingCount: 5,
  averageRating: 4.6,
  reason: '1 open request, 14 similar requests resolved in 90 days, rated 4.6 on average.',
  handedBack: false,
  ...over,
});

const suggestion = (over: Partial<AssigneeSuggestions> = {}): AssigneeSuggestions => ({
  candidates: [
    candidate({}),
    candidate({
      assigneeId: 5,
      fullName: 'Sam Assignee',
      rank: 2,
      isRecommended: false,
      openRequests: 4,
      overdueRequests: 1,
      resolvedSimilar: 0,
      ratingCount: 1,
      averageRating: null,
      reason: null,
    }),
  ],
  recommendedAssigneeId: 6,
  source: 'basic',
  label: 'Basic suggestion',
  interactionId: 31,
  windowDays: 90,
  note: null,
  ...over,
});

const httpError = (status: number) =>
  new HttpErrorResponse({ status, error: { status, title: 'x', detail: 'x' } });

function setup(
  options: {
    features?: Observable<AiFeatures>;
    suggestions?: () => Observable<AssigneeSuggestions>;
    detail?: RequestDetail;
  } = {},
) {
  const assign = vi.fn(() => of({ ...request, assigneeName: 'Neha Assignee' }));
  const suggestions = vi.fn(options.suggestions ?? (() => of(suggestion())));
  const success = vi.fn();
  TestBed.configureTestingModule({
    providers: [
      { provide: RequestsService, useValue: { assign } },
      {
        provide: AiService,
        useValue: {
          features: () => options.features ?? of({ intake: true, assigneeSuggestion: true, workbench: true, digest: true, assistant: false, requesterAssistant: false, adminAssistant: false }),
          assigneeSuggestions: suggestions,
        },
      },
      { provide: Notifier, useValue: { success } },
    ],
  });
  const fixture: ComponentFixture<AssignCard> = TestBed.createComponent(AssignCard);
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
  const select = () => byId('assign-select') as HTMLSelectElement;
  const suggest = async () => {
    byId('assign-suggest-btn')!.click();
    await settle();
  };
  const submit = async () => {
    byId('assign-btn')!.click();
    await settle();
  };
  return { fixture, element, byId, settle, select, suggest, submit, assign, suggestions, done };
}

describe('AssignCard suggestion', () => {
  it('offers the suggestion only when the feature is on', () => {
    const on = setup();
    expect(on.byId('assign-suggest-btn')).not.toBeNull();
    TestBed.resetTestingModule();

    const off = setup({ features: of({ intake: true, assigneeSuggestion: false, workbench: true, digest: true, assistant: false, requesterAssistant: false, adminAssistant: false }) });
    expect(off.byId('assign-suggestion-area')).toBeNull();
    expect(off.byId('assign-select')).not.toBeNull();
    TestBed.resetTestingModule();

    const unknown = setup({ features: throwError(() => httpError(500)) });
    expect(unknown.byId('assign-suggestion-area')).toBeNull();
  });

  it('asks only when pressed, then shows the pick, the reason and where it came from', async () => {
    const { byId, suggest, suggestions } = setup();
    expect(suggestions).not.toHaveBeenCalled();

    await suggest();

    expect(suggestions).toHaveBeenCalledWith(12);
    expect(byId('assign-suggestion-name-text')?.textContent?.trim()).toBe('Neha Assignee');
    expect(byId('assign-suggestion-reason-text')?.textContent).toContain(
      '14 similar requests resolved in 90 days',
    );
    expect(byId('assign-suggestion-label-text')?.textContent?.trim()).toBe('Basic suggestion');
    expect(byId('assign-suggest-btn')?.textContent).toContain('Suggest again');
  });

  it('marks the pick in the list and fills it in only when asked, never assigning on its own', async () => {
    const { select, byId, suggest, settle, assign } = setup();
    await suggest();

    const options = Array.from(select().options).map((option) => option.textContent?.trim());
    expect(options.find((text) => text?.startsWith('Neha'))).toContain('suggested');
    expect(options.find((text) => text?.startsWith('Sam'))).not.toContain('suggested');
    expect(select().selectedIndex).toBe(0);

    byId('assign-suggestion-choose-btn')!.click();
    await settle();

    expect(select().selectedOptions[0].textContent).toContain('Neha');
    expect(assign).not.toHaveBeenCalled();
  });

  it('shows the numbers behind the ranking, with the people who cannot take it marked', async () => {
    const { byId, element, suggest, settle } = setup({
      suggestions: () =>
        of(
          suggestion({
            candidates: [
              candidate({}),
              candidate({
                assigneeId: 5,
                fullName: 'Sam Assignee',
                rank: 2,
                isRecommended: false,
                isAvailable: false,
                linkedToSubCategory: false,
                isCurrent: true,
                averageRating: null,
                reason: null,
              }),
            ],
          }),
        ),
    });
    await suggest();
    expect(byId('assign-suggestion-numbers')).toBeNull();

    byId('assign-suggestion-why-btn')!.click();
    await settle();

    const rows = Array.from(element.querySelectorAll('[data-testid="assign-suggestion-row"]'));
    expect(rows).toHaveLength(2);
    expect(rows[0].textContent).toContain('Suggested');
    expect(rows[0].textContent).toContain('4.6');
    expect(rows[1].textContent).toContain('Current');
    expect(rows[1].textContent).toContain('Unavailable');
    expect(rows[1].textContent).toContain('Not linked');
    expect(byId('assign-suggestion-why-btn')?.getAttribute('aria-expanded')).toBe('true');
  });

  it('says why there is no pick, and has nothing to choose', async () => {
    const { byId, suggest } = setup({
      suggestions: () =>
        of(
          suggestion({
            recommendedAssigneeId: null,
            interactionId: null,
            note: 'Nobody else is available and linked to Hardware.',
            candidates: [candidate({ isRecommended: false, reason: null })],
          }),
        ),
    });

    await suggest();

    expect(byId('assign-suggestion-none-text')?.textContent).toContain('Nobody else is available');
    expect(byId('assign-suggestion-choose-btn')).toBeNull();
  });

  it('counts the suggestion as used only when the pick is the one assigned', async () => {
    const picked = setup();
    await picked.suggest();
    picked.byId('assign-suggestion-choose-btn')!.click();
    await picked.settle();
    await picked.submit();
    expect(picked.assign).toHaveBeenCalledWith(12, 6, 'AAAAAAAAB9E=', 31);
    TestBed.resetTestingModule();

    const other = setup();
    await other.suggest();
    other.select().value = other.select().options[1].value;
    other.select().dispatchEvent(new Event('change'));
    await other.settle();
    await other.submit();
    expect(other.assign).toHaveBeenCalledWith(12, 5, 'AAAAAAAAB9E=', null);
    TestBed.resetTestingModule();

    const unaided = setup();
    unaided.select().value = unaided.select().options[2].value;
    unaided.select().dispatchEvent(new Event('change'));
    await unaided.settle();
    await unaided.submit();
    expect(unaided.assign).toHaveBeenCalledWith(12, 6, 'AAAAAAAAB9E=', null);
  });

  it('forgets the suggestion once the request is assigned', async () => {
    const { byId, suggest, settle, submit, done } = setup();
    await suggest();
    byId('assign-suggestion-choose-btn')!.click();
    await settle();

    await submit();

    expect(done).toHaveBeenCalledTimes(1);
    expect(byId('assign-suggestion')).toBeNull();
  });

  it('says who asks to hand it over, beside the list the Admin chooses from', async () => {
    const { fixture, byId, settle } = setup();
    expect(byId('assign-reassign-ask-text')).toBeNull();

    fixture.componentRef.setInput('request', {
      ...request,
      reassignAsk: {
        askedByName: 'Sam Assignee',
        reason: 'I do not know this model.',
        askedAt: '2026-12-08T15:00:00Z',
      },
    });
    await settle();

    expect(byId('assign-reassign-ask-text')!.textContent).toContain('Sam Assignee asks for someone');
    expect(byId('assign-reassign-ask-text')!.textContent).toContain('I do not know this model.');
  });

  it('marks someone who asked to hand this request over before', async () => {
    const { byId, suggest, settle } = setup({
      suggestions: () => of(suggestion({ candidates: [candidate({ handedBack: true })] })),
    });
    await suggest();
    byId('assign-suggestion-why-btn')!.click();
    await settle();

    expect(byId('assign-suggestion-row-handed-back-text')).not.toBeNull();
  });

  it('drops a suggestion that arrives after the request has changed', async () => {
    const pending = new Subject<AssigneeSuggestions>();
    const { fixture, byId, settle } = setup({ suggestions: () => pending });
    byId('assign-suggest-btn')!.click();
    fixture.componentRef.setInput('request', { ...request, rowVersion: 'AAAAAAAAB9I=' });
    await settle();
    pending.next(suggestion());
    await settle();

    expect(byId('assign-suggestion')).toBeNull();
  });

  it('forgets the suggestion when another request is shown', async () => {
    const { fixture, byId, suggest, settle } = setup();
    await suggest();
    expect(byId('assign-suggestion')).not.toBeNull();

    fixture.componentRef.setInput('request', { ...request, id: 13 });
    await settle();

    expect(byId('assign-suggestion')).toBeNull();
  });

  it('shows a waiting state and does not ask twice at once', async () => {
    const pending = new Subject<AssigneeSuggestions>();
    const { byId, settle, suggestions } = setup({ suggestions: () => pending });

    byId('assign-suggest-btn')!.click();
    await settle();
    expect((byId('assign-suggest-btn') as HTMLButtonElement).disabled).toBe(true);
    byId('assign-suggest-btn')!.click();

    expect(suggestions).toHaveBeenCalledTimes(1);
    pending.next(suggestion());
    pending.complete();
    await settle();
    expect((byId('assign-suggest-btn') as HTMLButtonElement).disabled).toBe(false);
  });

  it.each([
    [429, 'Try again in a minute'],
    [409, 'not available for this request'],
    [404, 'not available for this request'],
    [500, 'could not be made right now'],
  ])('says so on a %i and leaves the list to choose from', async (status, text) => {
    const { byId, suggest } = setup({ suggestions: () => throwError(() => httpError(status)) });

    await suggest();

    expect(byId('assign-suggestion-note-text')?.textContent).toContain(text);
    expect(byId('assign-suggestion')).toBeNull();
    expect(byId('assign-select')).not.toBeNull();
  });
});
