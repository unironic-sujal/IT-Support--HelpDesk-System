import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { AiService } from '../core/api/ai.service';
import { Dashboard, VolumeQuery, VolumeReport } from '../core/api/reports.models';
import { ReportsService } from '../core/api/reports.service';
import { DashboardPage } from './dashboard-page';

const dashboard = (over: Partial<Dashboard> = {}): Dashboard => ({
  generatedAt: '2026-12-12T09:00:00Z',
  counts: {
    all: 20,
    open: 12,
    unassigned: 1,
    waitingForApproval: 2,
    approvalWaitingTooLong: 1,
    atRisk: 3,
    overdue: 1,
    reopened: 1,
    resolved: 8,
  },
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
    {
      id: 9,
      reference: 'IT-000009',
      title: 'Build cluster unreachable',
      subCategoryId: 4,
      priority: 'High',
      assigneeName: 'Neha Assignee',
      slaState: 'AtRisk',
      remainingMinutes: 75,
    },
  ],
  resolvedOutages: 2,
  workload: [
    { assigneeId: 6, fullName: 'Neha Assignee', isAvailable: false, open: 4, overdue: 1 },
    { assigneeId: 5, fullName: 'Sam Assignee', isAvailable: true, open: 5, overdue: 0 },
  ],
  expiringVpn: [
    {
      requestId: 2,
      reference: 'IT-000002',
      requesterName: 'Priya Requester',
      title: 'Production log VPN',
      expiryDate: '2026-12-18',
      daysLeft: 6,
    },
  ],
  vpnExpiringWithinDays: 14,
  averageResolveMinutes: 378,
  averageResolveWindowDays: 30,
  approvalReminderAfterWorkingDays: 2,
  satisfaction: { average: 4.5, count: 2, windowDays: 30 },
  aiUsage: {
    windowDays: 30,
    intakeEnabled: true,
    intakeDrafts: 8,
    intakeUsed: 5,
    suggestionsEnabled: true,
    suggestions: 1,
    suggestionsUsed: 1,
    workbenchEnabled: true,
    prioritySuggestions: 3,
    prioritySuggestionsUsed: 2,
    catchUps: 4,
    replyDrafts: 3,
    replyDraftsUsed: 1,
    digestEnabled: true,
    digests: 2,
  },
  ...over,
});

const volume = (): VolumeReport => ({
  from: '2026-11-13',
  to: '2026-12-12',
  granularity: 'Day',
  created: 14,
  resolved: 11,
  completionPercent: 79,
  averageResolveMinutes: 200,
  slaMetPercent: 91,
  satisfactionAverage: 4.5,
  satisfactionCount: 2,
  previous: {
    from: '2026-10-14',
    to: '2026-11-12',
    created: 10,
    resolved: 9,
    completionPercent: 90,
    averageResolveMinutes: 240,
    slaMetPercent: 88,
    satisfactionAverage: 4,
    satisfactionCount: 3,
  },
  points: [
    { periodStart: '2026-12-10', created: 3, resolved: 1 },
    { periodStart: '2026-12-11', created: 0, resolved: 2 },
  ],
  bySubCategory: [
    {
      subCategoryId: 1,
      name: 'Hardware',
      created: 14,
      resolvedOfCreated: 11,
      completionPercent: 79,
      averageResolveMinutes: 200,
    },
  ],
});

async function render(
  options: { dashboard?: Dashboard; dashboardError?: boolean; volumeError?: boolean } = {},
) {
  const dashboardCall = vi.fn(() =>
    options.dashboardError
      ? throwError(() => new HttpErrorResponse({ status: 500 }))
      : of(options.dashboard ?? dashboard()),
  );
  const volumes = vi.fn<(query: VolumeQuery) => unknown>(() =>
    options.volumeError ? throwError(() => new HttpErrorResponse({ status: 500 })) : of(volume()),
  );
  await TestBed.configureTestingModule({
    imports: [DashboardPage],
    providers: [
      provideRouter([]),
      { provide: AiService, useValue: { digest: vi.fn() } },
      { provide: ReportsService, useValue: { dashboard: dashboardCall, volumes } },
    ],
  }).compileComponents();

  const fixture = TestBed.createComponent(DashboardPage);
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
  return { fixture, element: fixture.nativeElement as HTMLElement, dashboardCall, volumes };
}

const one = (element: HTMLElement, id: string) =>
  element.querySelector<HTMLElement>(`[data-testid="${id}"]`);
const all = (element: HTMLElement, id: string) =>
  Array.from(element.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`));
const text = (element: HTMLElement, id: string) =>
  one(element, id)?.textContent?.replace(/\s+/g, ' ').trim();

describe('DashboardPage', () => {
  it('shows the four click-through cards with their counts', async () => {
    const { element } = await render();

    expect(text(element, 'dashboard-open-value-text')).toBe('12');
    expect(text(element, 'dashboard-unassigned-value-text')).toBe('1');
    expect(text(element, 'dashboard-overdue-value-text')).toBe('1');
    expect(text(element, 'dashboard-outages-value-text')).toBe('1');
    expect(one(element, 'dashboard-open-card')?.getAttribute('href')).toBe(
      '/admin/requests?view=Open',
    );
    expect(one(element, 'dashboard-unassigned-card')?.getAttribute('href')).toBe(
      '/admin/requests?view=Unassigned',
    );
    expect(one(element, 'dashboard-overdue-card')?.getAttribute('href')).toBe(
      '/admin/requests?view=Overdue',
    );
    expect(one(element, 'dashboard-outages-card')?.getAttribute('href')).toBe(
      '/admin/requests?view=Open&subCategoryId=4',
    );
  });

  it('says what the open count is made of and what share of the queue the other counts are', async () => {
    const { element } = await render();

    expect(text(element, 'dashboard-open-mix-text')).toBe('4 new · 6 in progress · 2 on hold');
    expect(one(element, 'dashboard-unassigned-card')?.textContent).toContain(
      '8% of the open queue',
    );
    expect(one(element, 'dashboard-overdue-card')?.textContent).toContain('8% of the open queue');
    expect(one(element, 'dashboard-outages-card')?.textContent).toContain('2 resolved to date');
  });

  it('splits the open queue by SLA state, leaving requests on hold out of on track and out of late', async () => {
    const { element } = await render();

    // 12 open, minus 3 at risk, 1 overdue and 2 on hold.
    expect(text(element, 'dashboard-on-track-value-text')).toBe('6');
    expect(text(element, 'dashboard-at-risk-value-text')).toBe('3');
    expect(text(element, 'dashboard-sla-overdue-value-text')).toBe('1');
    expect(text(element, 'dashboard-on-hold-value-text')).toBe('2');
    expect(text(element, 'dashboard-sla-summary-text')).toBe(
      '50% of the 12 open requests are on track.',
    );
    expect(
      one(element, 'dashboard-sla-card')?.querySelector('[role="img"]')?.getAttribute('aria-label'),
    ).toBe('On track 6, At risk 3, Overdue 1, On hold 2');
    expect(one(element, 'dashboard-sla-overdue-link')?.getAttribute('href')).toBe(
      '/admin/requests?view=Overdue',
    );
    expect(one(element, 'dashboard-on-hold-link')?.getAttribute('href')).toBe(
      '/admin/requests?status=BlockedWaitingForApproval',
    );
  });

  it('never shows a negative on-track count and says so when nothing is open', async () => {
    const odd = await render({
      dashboard: dashboard({ counts: { ...dashboard().counts, open: 3, atRisk: 3, overdue: 2 } }),
    });
    expect(text(odd.element, 'dashboard-on-track-value-text')).toBe('0');

    TestBed.resetTestingModule();
    const empty = await render({
      dashboard: dashboard({
        counts: { ...dashboard().counts, open: 0, atRisk: 0, overdue: 0, unassigned: 0 },
        byStatus: [],
      }),
    });
    expect(text(empty.element, 'dashboard-sla-summary-text')).toBe('Nothing is open right now.');
    expect(one(empty.element, 'dashboard-unassigned-card')?.textContent).toContain(
      '0% of the open queue',
    );
  });

  it('links the health counts to the list views they were counted from', async () => {
    const { element } = await render();

    expect(one(element, 'dashboard-at-risk-link')?.getAttribute('href')).toBe(
      '/admin/requests?view=AtRisk',
    );
    expect(one(element, 'dashboard-waiting-link')?.getAttribute('href')).toBe(
      '/admin/requests?view=WaitingForApproval',
    );
    expect(one(element, 'dashboard-approval-late-link')?.getAttribute('href')).toBe(
      '/admin/requests?view=ApprovalWaitingTooLong',
    );
    expect(one(element, 'dashboard-reopened-link')?.getAttribute('href')).toBe(
      '/admin/requests?view=Reopened',
    );
    expect(one(element, 'dashboard-resolved-link')?.getAttribute('href')).toBe(
      '/admin/requests?status=Resolved',
    );
    expect(text(element, 'dashboard-approval-late-link')).toContain('over 2 working days 1');
  });

  it('puts the open outages in one bar with a way to inspect the most urgent', async () => {
    const { element } = await render();

    expect(all(element, 'dashboard-outage-bar')).toHaveLength(1);
    expect(text(element, 'dashboard-outage-count-text')).toBe('1 open outage');
    expect(text(element, 'dashboard-outage-lead-text')).toBe(
      'IT-000009 · Build cluster unreachable · Assigned to Neha Assignee · SLA 1h 15m left',
    );
    expect(one(element, 'dashboard-outage-lead-link')?.getAttribute('href')).toBe('/requests/9');
    expect(one(element, 'dashboard-outage-toggle-btn')).toBeNull();
  });

  it('says there is no outage, without a link, when none is open', async () => {
    const { element } = await render({ dashboard: dashboard({ openOutages: [] }) });

    expect(text(element, 'dashboard-outage-none-text')).toBe(
      'No open outages. 2 outages resolved to date.',
    );
    expect(text(element, 'dashboard-outages-value-text')).toBe('0');
    expect(one(element, 'dashboard-outages-card')?.getAttribute('href')).toBeNull();
  });

  it('lists the busiest Assignee first, with availability, open and overdue counts', async () => {
    const { element } = await render();

    const rows = all(element, 'dashboard-workload-row');
    expect(rows).toHaveLength(2);
    expect(rows[0].textContent).toContain('Sam Assignee');
    expect(text(rows[0], 'dashboard-workload-availability-text')).toBe('Available');
    expect(text(rows[0], 'dashboard-workload-count-text')).toBe('5 open · 0 overdue');
    expect(text(rows[1], 'dashboard-workload-availability-text')).toBe('Unavailable');
    expect(text(rows[1], 'dashboard-workload-count-text')).toBe('4 open · 1 overdue');
    expect(rows[1].querySelector('a')?.getAttribute('href')).toBe(
      '/admin/requests?assigneeId=6&view=Open',
    );
    expect(text(element, 'dashboard-workload-summary-text')).toBe(
      '9 open · 1 overdue · 1 of 2 available',
    );
    expect(rows[1].querySelector('[role="img"]')?.getAttribute('aria-label')).toBe(
      '4 open requests, 1 overdue',
    );
  });

  it('says so when there is no active Assignee', async () => {
    const { element } = await render({ dashboard: dashboard({ workload: [] }) });

    expect(text(element, 'dashboard-workload-empty-text')).toBe(
      'There are no active Assignees yet.',
    );
    expect(text(element, 'dashboard-workload-summary-text')).toBe(
      '0 open · 0 overdue · 0 of 0 available',
    );
  });

  it('shows the counts by status and open priority, highest priority first', async () => {
    const { element } = await render();

    expect(all(element, 'dashboard-status-count-text').map((item) => item.textContent)).toEqual([
      '4',
      '6',
      '2',
      '8',
    ]);
    expect(all(element, 'dashboard-priority-row').map((item) => item.textContent?.trim())).toEqual([
      'Critical1',
      'High3',
      'Medium6',
      'Low2',
    ]);
    expect(all(element, 'dashboard-priority-row')[0].getAttribute('href')).toBe(
      '/admin/requests?view=Open&priority=Critical',
    );
    expect(all(element, 'dashboard-status-row')[1].getAttribute('href')).toBe(
      '/admin/requests?status=InProgress',
    );
  });

  it('lists VPN access that ends soon with the days left', async () => {
    const { element } = await render();

    expect(text(element, 'dashboard-vpn-count-text')).toBe('1 active grant ends within 14 days');
    expect(text(element, 'dashboard-vpn-expiry-text')).toBe('Expires 18 Dec 2026 (in 6 days)');
    expect(one(element, 'dashboard-vpn-reference-link')?.getAttribute('href')).toBe('/requests/2');
    expect(
      one(element, 'dashboard-vpn-row')?.querySelector('[role="img"]')?.getAttribute('aria-label'),
    ).toBe('Ends in 6 days');
  });

  it('says so when no VPN access ends soon', async () => {
    const { element } = await render({ dashboard: dashboard({ expiringVpn: [] }) });

    expect(text(element, 'dashboard-vpn-empty-text')).toBe(
      'No VPN access ends in the next 14 days.',
    );
  });

  it('shows when the figures were taken', async () => {
    const { element } = await render();

    expect(text(element, 'dashboard-updated-text')).toMatch(/^Live · updated \d\d:\d\d$/);
  });

  it('shows how much the AI help was used, only for the features that are on, and nothing when both are off', async () => {
    const both = await render();
    expect(text(both.element, 'dashboard-ai-usage-text')).toBe(
      'AI help (30d): 8 chat drafts, 5 raised · 1 suggestion, 1 followed · 3 priority suggestions, 2 followed · 4 catch-ups · 3 reply drafts, 1 posted · 2 digests',
    );

    TestBed.resetTestingModule();
    const chatOnly = await render({
      dashboard: dashboard({
        aiUsage: {
          windowDays: 30,
          intakeEnabled: true,
          intakeDrafts: 1,
          intakeUsed: 0,
          suggestionsEnabled: false,
          suggestions: 0,
          suggestionsUsed: 0,
          workbenchEnabled: false,
          prioritySuggestions: 0,
          prioritySuggestionsUsed: 0,
          catchUps: 0,
          replyDrafts: 0,
          replyDraftsUsed: 0,
          digestEnabled: false,
          digests: 0,
        },
      }),
    });
    expect(text(chatOnly.element, 'dashboard-ai-usage-text')).toBe(
      'AI help (30d): 1 chat draft, 0 raised',
    );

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

  it('shows an error with a retry when the dashboard cannot be loaded', async () => {
    const { element } = await render({ dashboardError: true });

    expect(one(element, 'dashboard-error')).not.toBeNull();
    expect(all(element, 'dashboard-open-card')).toHaveLength(0);
  });

  it('keeps the dashboard when only the trends fail, and the trends when only the dashboard fails', async () => {
    const trendsDown = await render({ volumeError: true });
    expect(text(trendsDown.element, 'dashboard-open-value-text')).toBe('12');
    expect(one(trendsDown.element, 'dashboard-trend-error')).not.toBeNull();

    TestBed.resetTestingModule();
    const dashboardDown = await render({ dashboardError: true });
    expect(one(dashboardDown.element, 'dashboard-trend-tiles')).not.toBeNull();
  });

  it('asks again for the queue and for the trends when Refresh is pressed', async () => {
    const { fixture, element, dashboardCall, volumes } = await render();
    expect(dashboardCall).toHaveBeenCalledTimes(1);
    expect(volumes).toHaveBeenCalledTimes(1);

    one(element, 'dashboard-refresh-btn')!.click();
    fixture.detectChanges();
    await fixture.whenStable();

    expect(dashboardCall).toHaveBeenCalledTimes(2);
    expect(volumes).toHaveBeenCalledTimes(2);
  });
});
