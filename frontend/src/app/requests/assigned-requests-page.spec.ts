import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { CatalogService } from '../core/api/catalog.service';
import { AssignedRequestItem, AssignedRequestsFilters, AssignedSummary } from '../core/api/requests.models';
import { RequestsService } from '../core/api/requests.service';
import { AssignedRequestsPage } from './assigned-requests-page';

const row = (over: Partial<AssignedRequestItem>): AssignedRequestItem => ({
  id: 1,
  reference: 'IT-000001',
  title: 'Laptop will not boot',
  subCategory: 'Hardware',
  requesterName: 'Ravi Requester',
  priority: 'Medium',
  status: 'New',
  holdReason: null,
  sla: { state: 'OnTrack', dueAt: '2026-12-09T14:30:00Z', targetMinutes: 1440, usedMinutes: 10, remainingMinutes: 1430 },
  createdAt: '2026-12-08T14:30:00Z',
  requesterReplied: false,
  ...over,
});

const COUNTS: AssignedSummary = {
  open: 9,
  atRisk: 2,
  onHold: 3,
  resolvedThisWeek: 4,
  overdue: 1,
  requesterReplied: 2,
  total: 20,
  new: 4,
  inProgress: 2,
  resolved: 11,
  isAvailable: true,
  subCategories: ['Hardware', 'Network / Wi-Fi'],
};

const paused = { state: 'Paused' as const, dueAt: null, targetMinutes: 1440, usedMinutes: 10, remainingMinutes: 1430 };

async function render(options: { params?: Record<string, string>; counts?: Partial<AssignedSummary>; empty?: boolean } = {}) {
  const items = options.empty ? [] : [
    row({ id: 2, reference: 'IT-000002', status: 'BlockedWaitingForApproval', holdReason: 'Information', requesterReplied: true, sla: paused }),
    row({ id: 3, reference: 'IT-000003', status: 'BlockedWaitingForApproval', holdReason: 'Information', sla: paused }),
  ];
  const getAssigned = vi.fn<(filters: AssignedRequestsFilters) => unknown>(() => of({ items, page: 1, pageSize: 10, totalCount: items.length }));
  await TestBed.configureTestingModule({
    imports: [AssignedRequestsPage],
    providers: [
      provideRouter([]),
      { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(options.params ?? {}) } } },
      { provide: RequestsService, useValue: { getAssigned, getAssignedSummary: () => of({ ...COUNTS, ...options.counts }) } },
      { provide: CatalogService, useValue: { getSubCategoryFilterOptions: () => of([]) } },
    ],
  }).compileComponents();
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);

  const fixture = TestBed.createComponent(AssignedRequestsPage);
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  const find = (id: string) => element.querySelector<HTMLElement>(`[data-testid="${id}"]`);

  return {
    element,
    find,
    navigate,
    text: (id: string) => find(id)?.textContent?.replace(/\s+/g, ' ').trim(),
    asked: () => getAssigned.mock.lastCall?.[0],
    click: (id: string) => {
      find(id)?.click();
      fixture.detectChanges();
    },
    choose: (id: string, value: string) => {
      const select = find(id) as HTMLSelectElement;
      select.value = value;
      select.dispatchEvent(new Event('change'));
      fixture.detectChanges();
    },
    selected: () => [...element.querySelectorAll('[role="tab"][aria-selected="true"]')].map((tab) => tab.getAttribute('data-testid')),
  };
}

describe('AssignedRequestsPage', () => {
  it('opens on the open requests, with a count on every tab', async () => {
    const page = await render();

    expect(page.selected()).toEqual(['assigned-requests-view-open-btn']);
    expect(page.asked()).toMatchObject({ view: 'Open', status: '', sort: 'Urgency', descending: false });
    expect([...page.element.querySelectorAll('[role="tab"]')].map((tab) => tab.textContent?.replace(/\s+/g, ' ').trim())).toEqual([
      'All (20)',
      'Open (9)',
      'New (4)',
      'In progress (2)',
      'Waiting (3)',
      'At risk (2)',
      'Overdue (1)',
      'Resolved (11)',
    ]);
  });

  it.each([
    ['all', { view: 'All', status: '' }],
    ['new', { view: 'Open', status: 'New' }],
    ['in-progress', { view: 'Open', status: 'InProgress' }],
    ['waiting', { view: 'Open', status: 'BlockedWaitingForApproval' }],
    ['at-risk', { view: 'AtRisk', status: '' }],
    ['overdue', { view: 'Overdue', status: '' }],
    ['resolved', { view: 'Open', status: 'Resolved' }],
  ])('the %s tab asks for its own requests and is the one selected', async (name, filters) => {
    const page = await render({ params: { priority: 'High', page: '3' } });

    page.click(`assigned-requests-view-${name}-btn`);

    expect(page.asked()).toMatchObject({ ...filters, priority: 'High', page: 1 });
    expect(page.selected()).toEqual([`assigned-requests-view-${name}-btn`]);
  });

  it('opens the view in the link', async () => {
    const page = await render({ params: { view: 'Overdue' } });

    expect(page.asked()).toMatchObject({ view: 'Overdue' });
    expect(page.selected()).toEqual(['assigned-requests-view-overdue-btn']);
  });

  it('a status chosen in the list filter replaces the quick view', async () => {
    const page = await render({ params: { view: 'Overdue' } });

    page.choose('filter-status-select', 'New');

    expect(page.asked()).toMatchObject({ view: 'Open', status: 'New' });
    expect(page.selected()).toEqual(['assigned-requests-view-new-btn']);
  });

  it('marks only the request the requester has answered', async () => {
    const page = await render();
    const rows = [...page.element.querySelectorAll('[data-testid="assigned-requests-row"]')];

    expect(rows[0].textContent).toContain('Requester replied');
    expect(rows[0].querySelector('[data-testid="assigned-requests-work-btn"]')).not.toBeNull();
    expect(rows[1].textContent).not.toContain('Requester replied');
    expect(rows[1].querySelector('[data-testid="assigned-requests-open-btn"]')).not.toBeNull();
  });

  it('says how many were answered, shows just those, and goes back to the open requests', async () => {
    const page = await render();
    expect(page.text('assigned-requests-replied-text')).toBe('Requesters have answered your question on 2 requests still on hold.');

    page.click('assigned-requests-replied-btn');
    expect(page.asked()).toMatchObject({ view: 'RequesterReplied', status: '' });
    expect(page.navigate.mock.lastCall?.[1]?.queryParams).toMatchObject({ view: 'RequesterReplied' });
    expect(page.selected()).toEqual([]);
    expect(page.find('assigned-requests-replied-banner')).toBeNull();

    page.click('assigned-requests-replied-clear-btn');
    expect(page.asked()).toMatchObject({ view: 'Open' });
    expect(page.find('assigned-requests-replied-banner')).not.toBeNull();
  });

  it('uses the singular for one answer and says nothing when there is none', async () => {
    const one = await render({ counts: { requesterReplied: 1 } });
    expect(one.text('assigned-requests-replied-text')).toBe('A requester has answered your question on 1 request still on hold.');

    TestBed.resetTestingModule();
    const none = await render({ counts: { requesterReplied: 0 } });
    expect(none.find('assigned-requests-replied-banner')).toBeNull();
  });

  it('says whether new requests come to the Assignee, and an empty queue does not promise any when they do not', async () => {
    const available = await render({ empty: true });
    expect(available.text('availability-status-text')).toContain('Available');
    expect(available.text('availability-detail-text')).toContain('Hardware, Network / Wi-Fi');
    expect(available.text('assigned-requests-empty-card')).toContain('are assigned to you automatically');

    for (const counts of [{ isAvailable: false }, { subCategories: [] }]) {
      TestBed.resetTestingModule();
      const page = await render({ empty: true, counts });
      expect(page.text('availability-detail-text')).toContain('not assigned to you automatically');
      expect(page.text('assigned-requests-empty-card')).toContain('No new requests are assigned to you automatically at the moment.');
    }
  });

  it('adds the overdue requests to the attention card, because the at-risk count leaves them out', async () => {
    const page = await render();

    expect(page.text('assigned-requests-at-risk-stat')).toContain('At risk or overdue3');
  });
});
