import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { Dashboard, VolumeQuery, VolumeReport } from '../core/api/reports.models';
import { AiService } from '../core/api/ai.service';
import { ReportsService } from '../core/api/reports.service';
import { DashboardPage } from './dashboard-page';

const dashboard = (over: Partial<Dashboard> = {}): Dashboard => ({
  generatedAt: '2026-12-12T09:00:00Z',
  counts: { all: 20, open: 12, unassigned: 1, waitingForApproval: 2, approvalWaitingTooLong: 1, atRisk: 3, overdue: 1, reopened: 1, resolved: 8 },
  byStatus: [
    { status: 'New', count: 4 },
    { status: 'InProgress', count: 6 },
    { status: 'BlockedWaitingForApproval', count: 2 },
    { status: 'Resolved', count: 8 },
  ],
  openByPriority: [
    { priority: 'Low', count: 2 },
    { priority: 'Medium', count: 6 },
    { priority: 'High', count: 3 },
    { priority: 'Critical', count: 1 },
  ],
  openOutages: [
    { id: 9, reference: 'IT-000009', title: 'Build cluster unreachable', subCategoryId: 4, priority: 'High', assigneeName: 'Neha Assignee', slaState: 'AtRisk', remainingMinutes: 75 },
  ],
  resolvedOutages: 2,
  workload: [
    { assigneeId: 5, fullName: 'Sam Assignee', isAvailable: true, open: 5, overdue: 0 },
    { assigneeId: 6, fullName: 'Neha Assignee', isAvailable: false, open: 4, overdue: 1 },
  ],
  expiringVpn: [{ requestId: 2, reference: 'IT-000002', requesterName: 'Priya Requester', title: 'Production log VPN', expiryDate: '2026-12-18', daysLeft: 6 }],
  vpnExpiringWithinDays: 14,
  averageResolveMinutes: 378,
  averageResolveWindowDays: 30,
  approvalReminderAfterWorkingDays: 2,
  satisfaction: { average: 4.5, count: 2, windowDays: 30 },
  aiUsage: { windowDays: 30, intakeEnabled: true, intakeDrafts: 8, intakeUsed: 5, suggestionsEnabled: true, suggestions: 1, suggestionsUsed: 1, workbenchEnabled: true, prioritySuggestions: 3, prioritySuggestionsUsed: 2, catchUps: 4, replyDrafts: 3, replyDraftsUsed: 1, digestEnabled: true, digests: 2 },
  ...over,
});

const volume = (over: Partial<VolumeReport> = {}): VolumeReport => ({
  from: '2026-11-13',
  to: '2026-12-12',
  granularity: 'Day',
  created: 14,
  resolved: 11,
  completionPercent: 79,
  averageResolveMinutes: 200,
  points: [
    { periodStart: '2026-12-10', created: 3, resolved: 1 },
    { periodStart: '2026-12-11', created: 0, resolved: 2 },
  ],
  bySubCategory: [{ subCategoryId: 1, name: 'Hardware', created: 14, resolvedOfCreated: 11, completionPercent: 79, averageResolveMinutes: 200 }],
  ...over,
});

async function render(options: { dashboard?: Dashboard; volume?: VolumeReport; dashboardError?: boolean; volumeError?: boolean } = {}) {
  const volumes = vi.fn<(query: VolumeQuery) => unknown>(() => (options.volumeError ? throwError(() => new HttpErrorResponse({ status: 500 })) : of(options.volume ?? volume())));
  await TestBed.configureTestingModule({
    imports: [DashboardPage],
    providers: [
      provideRouter([]),
      { provide: AiService, useValue: { digest: vi.fn() } },
      {
        provide: ReportsService,
        useValue: {
          dashboard: () => (options.dashboardError ? throwError(() => new HttpErrorResponse({ status: 500 })) : of(options.dashboard ?? dashboard())),
          volumes,
        },
      },
    ],
  }).compileComponents();

  const fixture = TestBed.createComponent(DashboardPage);
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
  return { fixture, element: fixture.nativeElement as HTMLElement, volumes };
}

const one = (element: HTMLElement, id: string) => element.querySelector<HTMLElement>(`[data-testid="${id}"]`);
const all = (element: HTMLElement, id: string) => Array.from(element.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`));
const text = (element: HTMLElement, id: string) => one(element, id)?.textContent?.replace(/\s+/g, ' ').trim();

describe('DashboardPage', () => {
  it('shows the four click-through cards with their counts', async () => {
    const { element } = await render();

    expect(text(element, 'dashboard-open-value-text')).toBe('12');
    expect(text(element, 'dashboard-unassigned-value-text')).toBe('1');
    expect(text(element, 'dashboard-overdue-value-text')).toBe('1');
    expect(text(element, 'dashboard-outages-value-text')).toBe('1');
    expect(one(element, 'dashboard-open-card')?.getAttribute('href')).toBe('/admin/requests?view=Open');
    expect(one(element, 'dashboard-unassigned-card')?.getAttribute('href')).toBe('/admin/requests?view=Unassigned');
    expect(one(element, 'dashboard-overdue-card')?.getAttribute('href')).toBe('/admin/requests?view=Overdue');
    expect(one(element, 'dashboard-outages-card')?.getAttribute('href')).toBe('/admin/requests?view=Open&subCategoryId=4');
  });

  it('links the health counts to the list views they were counted from', async () => {
    const { element } = await render();

    expect(one(element, 'dashboard-at-risk-link')?.getAttribute('href')).toBe('/admin/requests?view=AtRisk');
    expect(one(element, 'dashboard-approval-late-link')?.getAttribute('href')).toBe('/admin/requests?view=ApprovalWaitingTooLong');
    expect(one(element, 'dashboard-reopened-link')?.getAttribute('href')).toBe('/admin/requests?view=Reopened');
    expect(one(element, 'dashboard-resolved-link')?.getAttribute('href')).toBe('/admin/requests?status=Resolved');
    expect(text(element, 'dashboard-approval-late-link')).toContain('over 2 working days 1');
  });

  it('shows the open outage with its assignee and SLA, and a link to inspect it', async () => {
    const { element } = await render();

    expect(text(element, 'dashboard-outage-reference-text')).toBe('IT-000009');
    expect(text(element, 'dashboard-outage-summary-text')).toBe('Build cluster unreachable — Assigned to Neha Assignee (SLA: 1h 15m remaining)');
    expect(one(element, 'dashboard-outage-inspect-link')?.getAttribute('href')).toBe('/requests/9');
  });

  it('says there is no incident, without a strip or a link, when no outage is open', async () => {
    const { element } = await render({ dashboard: dashboard({ openOutages: [] }) });

    expect(all(element, 'dashboard-outage-strip')).toHaveLength(0);
    expect(text(element, 'dashboard-outages-value-text')).toBe('0');
    expect(one(element, 'dashboard-outages-card')?.getAttribute('href')).toBeNull();
  });

  it('words an overdue or an unassigned outage plainly', async () => {
    const { element } = await render({
      dashboard: dashboard({
        openOutages: [{ id: 9, reference: 'IT-000009', title: 'Mail down', subCategoryId: 4, priority: 'High', assigneeName: null, slaState: 'Overdue', remainingMinutes: -30 }],
      }),
    });

    expect(text(element, 'dashboard-outage-summary-text')).toBe('Mail down — Not assigned yet (SLA: 30m overdue)');
  });

  it('lists each Assignee with availability, open and overdue counts', async () => {
    const { element } = await render();

    const rows = all(element, 'dashboard-workload-row');
    expect(rows).toHaveLength(2);
    expect(rows[0].textContent).toContain('Sam Assignee');
    expect(text(rows[0], 'dashboard-workload-availability-text')).toBe('Available');
    expect(text(rows[0], 'dashboard-workload-count-text')).toBe('5 open · 0 overdue');
    expect(text(rows[1], 'dashboard-workload-availability-text')).toBe('Unavailable');
    expect(text(rows[1], 'dashboard-workload-count-text')).toBe('4 open · 1 overdue');
    expect(rows[1].querySelector('a')?.getAttribute('href')).toBe('/admin/requests?assigneeId=6&view=Open');
  });

  it('shows the counts by status and open priority, highest priority first', async () => {
    const { element } = await render();

    expect(all(element, 'dashboard-status-count-text').map((item) => item.textContent)).toEqual(['4', '6', '2', '8']);
    expect(all(element, 'dashboard-priority-row').map((item) => item.textContent?.trim())).toEqual(['Critical1', 'High3', 'Medium6', 'Low2']);
    expect(all(element, 'dashboard-priority-row')[0].getAttribute('href')).toBe('/admin/requests?view=Open&priority=Critical');
  });

  it('lists VPN access that ends soon with the days left', async () => {
    const { element } = await render();

    expect(text(element, 'dashboard-vpn-count-text')).toBe('1 active grant');
    expect(text(element, 'dashboard-vpn-expiry-text')).toBe('Expires 18 Dec 2026 (in 6 days)');
    expect(one(element, 'dashboard-vpn-reference-link')?.getAttribute('href')).toBe('/requests/2');
  });

  it('says so when no VPN access ends soon', async () => {
    const { element } = await render({ dashboard: dashboard({ expiringVpn: [] }) });

    expect(text(element, 'dashboard-vpn-empty-text')).toBe('No VPN access ends in the next 14 days.');
  });

  it('shows the average time to resolve, or n/a when nothing has been resolved', async () => {
    const first = await render();
    expect(text(first.element, 'dashboard-average-resolve-text')).toBe('Avg time to resolve (30d): 6h 18m');

    TestBed.resetTestingModule();
    const second = await render({ dashboard: dashboard({ averageResolveMinutes: null }) });
    expect(text(second.element, 'dashboard-average-resolve-text')).toContain('n/a');
  });

  it('shows how Requesters rated the last thirty days, or says nobody has yet', async () => {
    const first = await render();
    expect(text(first.element, 'dashboard-satisfaction-text')).toBe('Satisfaction (30d): 4.5 / 5 · 2 ratings');

    TestBed.resetTestingModule();
    const single = await render({ dashboard: dashboard({ satisfaction: { average: 5, count: 1, windowDays: 30 } }) });
    expect(text(single.element, 'dashboard-satisfaction-text')).toBe('Satisfaction (30d): 5.0 / 5 · 1 rating');

    TestBed.resetTestingModule();
    const none = await render({ dashboard: dashboard({ satisfaction: { average: null, count: 0, windowDays: 30 } }) });
    expect(text(none.element, 'dashboard-satisfaction-text')).toBe('Satisfaction (30d): no ratings yet');
  });

  it('shows how much the AI help was used, only for the features that are on, and nothing when both are off', async () => {
    const both = await render();
    expect(text(both.element, 'dashboard-ai-usage-text')).toBe('AI help (30d): 8 chat drafts, 5 raised · 1 suggestion, 1 followed · 3 priority suggestions, 2 followed · 4 catch-ups · 3 reply drafts, 1 posted · 2 digests');

    TestBed.resetTestingModule();
    const chatOnly = await render({
      dashboard: dashboard({ aiUsage: { windowDays: 30, intakeEnabled: true, intakeDrafts: 1, intakeUsed: 0, suggestionsEnabled: false, suggestions: 0, suggestionsUsed: 0, workbenchEnabled: false, prioritySuggestions: 0, prioritySuggestionsUsed: 0, catchUps: 0, replyDrafts: 0, replyDraftsUsed: 0, digestEnabled: false, digests: 0 } }),
    });
    expect(text(chatOnly.element, 'dashboard-ai-usage-text')).toBe('AI help (30d): 1 chat draft, 0 raised');

    TestBed.resetTestingModule();
    const off = await render({ dashboard: dashboard({ aiUsage: null }) });
    expect(off.element.querySelector('[data-testid="dashboard-ai-usage-text"]')).toBeNull();
  });

  it('shows the digest card only while the digest is switched on', async () => {
    const on = await render();
    expect(on.element.querySelector('[data-testid="digest-card"]')).not.toBeNull();

    TestBed.resetTestingModule();
    const off = await render({
      dashboard: dashboard({ aiUsage: { ...dashboard().aiUsage!, digestEnabled: false } }),
    });
    expect(off.element.querySelector('[data-testid="digest-card"]')).toBeNull();

    TestBed.resetTestingModule();
    const none = await render({ dashboard: dashboard({ aiUsage: null }) });
    expect(none.element.querySelector('[data-testid="digest-card"]')).toBeNull();
  });

  it('shows the volume report with a completion rate and a row per sub-category', async () => {
    const { element, volumes } = await render();

    expect(volumes).toHaveBeenCalledWith({ from: null, to: null, granularity: 'Day' });
    expect(text(element, 'dashboard-volume-summary-text')).toBe('14 created · 11 resolved · 79% completion rate');
    expect(all(element, 'dashboard-volume-bar')).toHaveLength(2);
    expect(text(element, 'dashboard-subcategory-count-text')).toBe('14 created · 11 resolved (79%) · avg 3h 20m');
    expect(one(element, 'dashboard-subcategory-name-link')?.getAttribute('href')).toBe('/admin/requests?subCategoryId=1');
    expect((one(element, 'dashboard-volume-from-input') as HTMLInputElement).value).toBe('2026-11-13');
  });

  it('loads the report again for week buckets and for a chosen range', async () => {
    const { fixture, element, volumes } = await render();

    one(element, 'dashboard-volume-week-btn')!.click();
    fixture.detectChanges();
    expect(volumes).toHaveBeenLastCalledWith({ from: null, to: null, granularity: 'Week' });

    const from = one(element, 'dashboard-volume-from-input') as HTMLInputElement;
    from.value = '2026-12-01';
    from.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(volumes).toHaveBeenLastCalledWith({ from: '2026-12-01', to: '2026-12-12', granularity: 'Week' });
  });

  it('refuses a range that ends before it starts without asking the server', async () => {
    const { fixture, element, volumes } = await render();
    const calls = volumes.mock.calls.length;

    const from = one(element, 'dashboard-volume-from-input') as HTMLInputElement;
    from.value = '2026-12-20';
    from.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    expect(text(element, 'dashboard-volume-range-error-text')).toBe('Choose a start date that is not after the end date.');
    expect(volumes.mock.calls.length).toBe(calls);
  });

  it('shows an empty state when nothing happened in the range', async () => {
    const { element } = await render({ volume: volume({ created: 0, resolved: 0, completionPercent: null, averageResolveMinutes: null, points: [], bySubCategory: [] }) });

    expect(one(element, 'dashboard-volume-empty')?.textContent).toContain('No requests in this range');
    expect(all(element, 'dashboard-volume-bar')).toHaveLength(0);
  });

  it('shows an error with a retry when the dashboard cannot be loaded', async () => {
    const { element } = await render({ dashboardError: true });

    expect(one(element, 'dashboard-error')).not.toBeNull();
    expect(all(element, 'dashboard-open-card')).toHaveLength(0);
  });

  it('keeps the dashboard when only the volume report fails', async () => {
    const { element } = await render({ volumeError: true });

    expect(text(element, 'dashboard-open-value-text')).toBe('12');
    expect(one(element, 'dashboard-volume-error')).not.toBeNull();
  });
});
