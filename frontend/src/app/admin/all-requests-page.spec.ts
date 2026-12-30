import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { CatalogService } from '../core/api/catalog.service';
import { AllRequestItem, AllRequestsFilters, PagedResult } from '../core/api/requests.models';
import { RequestsService } from '../core/api/requests.service';
import { RoutingService } from '../core/api/routing.service';
import { AllRequestsPage } from './all-requests-page';

/** A route whose query parameters are these, as the page reads them at the start and follows them after. */
const routeWith = (params: Record<string, string>) => ({ snapshot: { queryParamMap: convertToParamMap(params) }, queryParamMap: of(convertToParamMap(params)) });

const row = (over: Partial<AllRequestItem>): AllRequestItem => ({
  id: 1,
  reference: 'IT-000001',
  title: 'Laptop will not boot',
  subCategory: 'Hardware',
  requesterName: 'Ravi Requester',
  priority: 'Medium',
  status: 'New',
  holdReason: null,
  assigneeId: null,
  assigneeName: null,
  isOverdue: false,
  createdAt: '2026-12-08T14:30:00Z',
  reassignAsked: false,
  requesterReplied: false,
  ...over,
});

const page: PagedResult<AllRequestItem> = {
  items: [
    row({ id: 1, reference: 'IT-000001' }),
    row({ id: 2, reference: 'IT-000002', status: 'InProgress', assigneeId: 5, assigneeName: 'Neha Assignee', isOverdue: true }),
    row({ id: 3, reference: 'IT-000003', status: 'BlockedWaitingForApproval', holdReason: 'Approval' }),
    row({ id: 4, reference: 'IT-000004', status: 'Resolved', assigneeId: 5, assigneeName: 'Neha Assignee' }),
  ],
  page: 1,
  pageSize: 10,
  totalCount: 4,
};

async function render(reassignAsked = 0, requesterReplied = 0) {
  const getAll = vi.fn<(filters: AllRequestsFilters) => unknown>(() => of(page));
  await TestBed.configureTestingModule({
    imports: [AllRequestsPage],
    providers: [
      provideRouter([]),
      {
        provide: RequestsService,
        useValue: { getAll, getAllSummary: () => of({ all: 28, open: 20, unassigned: 1, waitingForApproval: 2, approvalWaitingTooLong: 1, atRisk: 3, overdue: 1, reopened: 0, resolved: 8, reassignAsked, requesterReplied }) },
      },
      { provide: CatalogService, useValue: { getSubCategoryFilterOptions: () => of([]) } },
      {
        provide: RoutingService,
        useValue: { get: () => of({ assignees: [{ id: 5, fullName: 'Neha Assignee' }], subCategories: [] }) },
      },
    ],
  }).compileComponents();

  const fixture = TestBed.createComponent(AllRequestsPage);
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
  return { fixture, element: fixture.nativeElement as HTMLElement, getAll };
}

const all = (element: HTMLElement, id: string) => Array.from(element.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`));

describe('AllRequestsPage', () => {
  it('shows the quick views with their counts and every request with its requester and assignee', async () => {
    const { element } = await render();

    expect(all(element, 'all-requests-tab-all-btn')[0].textContent).toContain('All (28)');
    expect(all(element, 'all-requests-tab-open-btn')[0].textContent).toContain('Open (20)');
    expect(all(element, 'all-requests-tab-unassigned-btn')[0].textContent).toContain('Unassigned (1)');
    expect(all(element, 'all-requests-tab-waiting-btn')[0].textContent).toContain('Waiting for Approval (2)');
    expect(all(element, 'all-requests-tab-overdue-btn')[0].textContent).toContain('Overdue (1)');
    expect(all(element, 'all-requests-row')).toHaveLength(4);
    expect(all(element, 'all-requests-assignee-text').map((item) => item.textContent?.trim())).toEqual(['Unassigned', 'Neha Assignee', 'Unassigned', 'Neha Assignee']);
    expect(all(element, 'all-requests-overdue-text')).toHaveLength(1);
  });

  it('always shows the quick views in order, with Open between All and Unassigned', async () => {
    const { element } = await render();

    const tabs = all(element, 'all-requests-tabs')[0].querySelectorAll('[role="tab"]');
    expect(Array.from(tabs).map((tab) => tab.textContent?.replace(/\s+/g, ' ').trim())).toEqual([
      'All (28)',
      'Open (20)',
      'Unassigned (1)',
      'Waiting for Approval (2)',
      'Overdue (1)',
    ]);
    expect(tabs[0].getAttribute('aria-selected')).toBe('true');
    expect(tabs[1].getAttribute('aria-selected')).toBe('false');
  });

  it('selects the Open tab, once, when the Dashboard links to the Open view', async () => {
    TestBed.overrideProvider(ActivatedRoute, { useValue: routeWith({ view: 'Open' }) });
    const { element } = await render();

    expect(all(element, 'all-requests-tab-open-btn')).toHaveLength(1);
    expect(all(element, 'all-requests-tab-open-btn')[0].getAttribute('aria-selected')).toBe('true');
    expect(all(element, 'all-requests-tab-all-btn')[0].getAttribute('aria-selected')).toBe('false');
  });

  it('offers Assign, Reassign, Inspect or Open depending on the request', async () => {
    const { element } = await render();

    expect(all(element, 'all-requests-assign-btn')).toHaveLength(1);
    expect(all(element, 'all-requests-reassign-btn')).toHaveLength(1);
    expect(all(element, 'all-requests-inspect-btn')).toHaveLength(1);
    expect(all(element, 'all-requests-open-btn')).toHaveLength(1);
  });

  it('loads again with the view when a quick view tab is chosen', async () => {
    const { fixture, element, getAll } = await render();

    all(element, 'all-requests-tab-overdue-btn')[0].click();
    fixture.detectChanges();

    expect(getAll).toHaveBeenLastCalledWith(expect.objectContaining({ view: 'Overdue', page: 1 }));
    expect(all(element, 'all-requests-tab-overdue-btn')[0].getAttribute('aria-selected')).toBe('true');
  });

  it('shows the "Reassign asked" tab only while an Assignee asks, and marks their requests', async () => {
    page.items[1].reassignAsked = true;
    const { element } = await render(2);
    page.items[1].reassignAsked = false;

    expect(all(element, 'all-requests-tab-reassign-btn')[0].textContent).toContain('Reassign asked (2)');
    expect(all(element, 'all-requests-tab-reassign-btn')[0].getAttribute('aria-selected')).toBe('false');
    expect(all(element, 'all-requests-reassign-text')).toHaveLength(1);

    TestBed.resetTestingModule();
    expect(all((await render(0)).element, 'all-requests-tab-reassign-btn')).toHaveLength(0);
  });

  it('keeps the "Reassign asked" tab while it is selected, even when nobody asks any more', async () => {
    TestBed.overrideProvider(ActivatedRoute, { useValue: routeWith({ view: 'ReassignAsked' }) });
    const { element, getAll } = await render(0);

    expect(all(element, 'all-requests-tab-reassign-btn')[0].getAttribute('aria-selected')).toBe('true');
    expect(getAll.mock.calls[0][0].view).toBe('ReassignAsked');
  });

  it('shows the "Requester replied" tab only while an answer waits on a hold, lists those and marks them', async () => {
    page.items[2].requesterReplied = true;
    const { fixture, element, getAll } = await render(1, 2);
    page.items[2].requesterReplied = false;

    const tabs = Array.from(all(element, 'all-requests-tabs')[0].querySelectorAll('[role="tab"]')).map((tab) => tab.textContent?.replace(/\s+/g, ' ').trim());
    expect(tabs.slice(5)).toEqual(['Requester replied (2)', 'Reassign asked (1)']);
    expect(all(element, 'all-requests-replied-text').map((item) => item.closest('tr')?.textContent)).toEqual([expect.stringContaining('IT-000003')]);

    all(element, 'all-requests-tab-replied-btn')[0].click();
    fixture.detectChanges();
    expect(getAll).toHaveBeenLastCalledWith(expect.objectContaining({ view: 'RequesterReplied', page: 1 }));
    expect(all(element, 'all-requests-tab-replied-btn')[0].getAttribute('aria-selected')).toBe('true');

    TestBed.resetTestingModule();
    expect(all((await render()).element, 'all-requests-tab-replied-btn')).toHaveLength(0);
  });

  it('keeps the "Requester replied" tab, the assignee and the other filters of an address when no answer waits any more', async () => {
    TestBed.overrideProvider(ActivatedRoute, { useValue: routeWith({ view: 'RequesterReplied', assigneeId: '5', priority: 'High' }) });
    const { element, getAll } = await render();

    expect(all(element, 'all-requests-tab-replied-btn')[0].getAttribute('aria-selected')).toBe('true');
    expect(getAll.mock.calls[0][0]).toMatchObject({ view: 'RequesterReplied', assigneeId: 5, priority: 'High' });
  });

  it('shows a tab for a view the Dashboard links to, only while that view is selected', async () => {
    TestBed.overrideProvider(ActivatedRoute, { useValue: routeWith({ view: 'AtRisk' }) });
    const { element } = await render();

    expect(all(element, 'all-requests-tab-at-risk-btn')[0].textContent).toContain('At risk (3)');
    expect(all(element, 'all-requests-tab-at-risk-btn')[0].getAttribute('aria-selected')).toBe('true');
    expect(all(element, 'all-requests-tab-reopened-btn')).toHaveLength(0);
  });

  it('"Unassigned only" in the assignee filter selects the Unassigned view, and a person clears it', async () => {
    const { fixture, element, getAll } = await render();
    const select = element.querySelector<HTMLSelectElement>('[data-testid="filter-assignee-select"]')!;

    select.value = 'unassigned';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(getAll).toHaveBeenLastCalledWith(expect.objectContaining({ view: 'Unassigned', assigneeId: null }));

    select.value = '5';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(getAll).toHaveBeenLastCalledWith(expect.objectContaining({ view: 'All', assigneeId: 5 }));
  });

  it('follows a link to the page it is already on, such as one from the assistant', async () => {
    const { fixture, element, getAll } = await render();
    const calls = getAll.mock.calls.length;

    await TestBed.inject(Router).navigateByUrl('/?view=Overdue&priority=High');
    await fixture.whenStable();
    fixture.detectChanges();

    expect(getAll).toHaveBeenCalledTimes(calls + 1);
    expect(getAll).toHaveBeenLastCalledWith(expect.objectContaining({ view: 'Overdue', priority: 'High', page: 1 }));
    expect(all(element, 'all-requests-tab-overdue-btn')[0].getAttribute('aria-selected')).toBe('true');
  });

  it('does not load the list twice for a filter the Admin chose, once the URL has caught up', async () => {
    const { fixture, element, getAll } = await render();
    const calls = getAll.mock.calls.length;

    element.querySelector<HTMLElement>('[data-testid="all-requests-tab-open-btn"]')!.click();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(getAll).toHaveBeenCalledTimes(calls + 1);
    expect(TestBed.inject(Router).url).toBe('/?view=Open');
  });
});
