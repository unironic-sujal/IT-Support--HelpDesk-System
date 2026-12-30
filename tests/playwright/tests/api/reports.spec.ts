import { APIRequestContext, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, users } from '../support/env';
import { changeStatus, raiseAssigned } from '../support/workflow';

interface Counts {
  all: number;
  open: number;
  unassigned: number;
  waitingForApproval: number;
  approvalWaitingTooLong: number;
  atRisk: number;
  overdue: number;
  reopened: number;
  resolved: number;
  reassignAsked: number;
  requesterReplied: number;
}

interface DashboardView {
  counts: Counts;
  byStatus: { status: string; count: number }[];
  openByPriority: { priority: string; count: number }[];
  openOutages: { id: number; reference: string; subCategoryId: number; priority: string; assigneeName: string | null; slaState: string }[];
  resolvedOutages: number;
  workload: { assigneeId: number; fullName: string; isAvailable: boolean; open: number; overdue: number }[];
  expiringVpn: unknown[];
  vpnExpiringWithinDays: number;
  averageResolveMinutes: number | null;
  averageResolveWindowDays: number;
  approvalReminderAfterWorkingDays: number;
}

interface VolumeView {
  from: string;
  to: string;
  granularity: string;
  created: number;
  resolved: number;
  completionPercent: number | null;
  slaMetPercent: number | null;
  satisfactionAverage: number | null;
  satisfactionCount: number;
  previous: {
    from: string;
    to: string;
    created: number;
    resolved: number;
    completionPercent: number | null;
    slaMetPercent: number | null;
    satisfactionCount: number;
  };
  points: { periodStart: string; created: number; resolved: number }[];
  bySubCategory: { subCategoryId: number; name: string; created: number; resolvedOfCreated: number }[];
}

const dashboard = async (request: APIRequestContext, headers: Record<string, string>) => {
  const response = await request.get(`${apiUrl}/api/admin/reports/dashboard`, { headers });
  expect(response.status()).toBe(200);
  return (await response.json()) as DashboardView;
};

const volumes = (request: APIRequestContext, headers: Record<string, string>, query = '') =>
  request.get(`${apiUrl}/api/admin/reports/volumes${query}`, { headers });

const listTotal = async (request: APIRequestContext, headers: Record<string, string>, query: string) => {
  const response = await request.get(`${apiUrl}/api/requests/all?pageSize=10&${query}`, { headers });
  expect(response.status()).toBe(200);
  return (await response.json()).totalCount as number;
};

const today = () => new Date().toISOString().slice(0, 10);

test.describe('Admin dashboard and reports', () => {
  test('only an Admin may read the dashboard or the volume report', async ({ request }) => {
    const requester = bearer(await loginAs(request, users.requester, '10.101.1.1'));
    const assignee = bearer(await loginAs(request, users.assignee, '10.101.1.2'));

    for (const path of ['/api/admin/reports/dashboard', '/api/admin/reports/volumes']) {
      expect((await request.get(`${apiUrl}${path}`)).status()).toBe(401);
      expect((await request.get(`${apiUrl}${path}`, { headers: requester })).status()).toBe(403);
      expect((await request.get(`${apiUrl}${path}`, { headers: assignee })).status()).toBe(403);
    }
  });

  test('every dashboard count equals the total of the list it links to', async ({ request }) => {
    const admin = bearer(await loginAs(request, users.admin, '10.101.2.1'));
    // Give the numbers something to count: one started request, one waiting for an answer and one resolved.
    const started = await raiseAssigned(request, '10.101.2');
    expect((await changeStatus(request, started.assignee, started.id, { toStatus: 'InProgress' })).status()).toBe(200);
    const done = await raiseAssigned(request, '10.101.3');
    await changeStatus(request, done.assignee, done.id, { toStatus: 'InProgress' });
    expect((await changeStatus(request, done.assignee, done.id, { toStatus: 'Resolved', comment: 'Fixed.' })).status()).toBe(200);

    const { counts } = await dashboard(request, admin);

    expect(counts.all).toBe(await listTotal(request, admin, 'view=All'));
    expect(counts.open).toBe(await listTotal(request, admin, 'view=Open'));
    expect(counts.unassigned).toBe(await listTotal(request, admin, 'view=Unassigned'));
    expect(counts.waitingForApproval).toBe(await listTotal(request, admin, 'view=WaitingForApproval'));
    expect(counts.approvalWaitingTooLong).toBe(await listTotal(request, admin, 'view=ApprovalWaitingTooLong'));
    expect(counts.atRisk).toBe(await listTotal(request, admin, 'view=AtRisk'));
    expect(counts.overdue).toBe(await listTotal(request, admin, 'view=Overdue'));
    expect(counts.reopened).toBe(await listTotal(request, admin, 'view=Reopened'));
    expect(counts.resolved).toBe(await listTotal(request, admin, 'status=Resolved'));
    expect(counts.reassignAsked).toBe(await listTotal(request, admin, 'view=ReassignAsked'));
    expect(counts.requesterReplied).toBe(await listTotal(request, admin, 'view=RequesterReplied'));
    expect(counts.open + counts.resolved).toBe(counts.all);
  });

  test('the breakdowns add up to the counts and list every status and priority', async ({ request }) => {
    const admin = bearer(await loginAs(request, users.admin, '10.101.3.1'));

    const data = await dashboard(request, admin);

    expect(data.byStatus.map((item) => item.status)).toEqual(['New', 'InProgress', 'BlockedWaitingForApproval', 'Resolved']);
    expect(data.byStatus.reduce((sum, item) => sum + item.count, 0)).toBe(data.counts.all);
    expect(data.openByPriority.map((item) => item.priority).sort()).toEqual(['Critical', 'High', 'Low', 'Medium']);
    expect(data.openByPriority.reduce((sum, item) => sum + item.count, 0)).toBe(data.counts.open);
    expect(data.vpnExpiringWithinDays).toBe(14);
    expect(data.averageResolveWindowDays).toBe(30);
    expect(data.approvalReminderAfterWorkingDays).toBe(2);
    expect(Array.isArray(data.expiringVpn)).toBe(true);
  });

  test('raising a request adds one to open, and resolving it moves it to resolved', async ({ request }) => {
    const admin = bearer(await loginAs(request, users.admin, '10.101.4.1'));
    const before = await dashboard(request, admin);

    const s = await raiseAssigned(request, '10.101.4');
    const raised = await dashboard(request, admin);
    expect(raised.counts.open).toBe(before.counts.open + 1);
    expect(raised.counts.all).toBe(before.counts.all + 1);
    expect(raised.byStatus.find((item) => item.status === 'New')!.count).toBe(before.byStatus.find((item) => item.status === 'New')!.count + 1);

    await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' });
    await changeStatus(request, s.assignee, s.id, { toStatus: 'Resolved', comment: 'Done.' });
    const resolved = await dashboard(request, admin);

    expect(resolved.counts.open).toBe(before.counts.open);
    expect(resolved.counts.resolved).toBe(before.counts.resolved + 1);
    expect(resolved.averageResolveMinutes).not.toBeNull();
  });

  test('an open outage appears with its assignee and leaves the strip once it is resolved', async ({ request }) => {
    const admin = bearer(await loginAs(request, users.admin, '10.101.5.1'));
    const before = await dashboard(request, admin);
    const s = await raiseAssigned(request, '10.101.5', 'outage');

    const raised = await dashboard(request, admin);
    const outage = raised.openOutages.find((item) => item.id === s.id);
    expect(outage, 'the new outage should be listed').toBeDefined();
    expect(outage!.assigneeName).toBe(s.assigneeName);
    expect(outage!.subCategoryId).toBe(4);
    expect(outage!.priority).toBe('High');
    expect(['OnTrack', 'AtRisk']).toContain(outage!.slaState);
    expect(raised.openOutages).toHaveLength(before.openOutages.length + 1);

    await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' });
    await changeStatus(request, s.assignee, s.id, { toStatus: 'Resolved', comment: 'Mail server restarted.' });
    const resolved = await dashboard(request, admin);

    expect(resolved.openOutages.some((item) => item.id === s.id)).toBe(false);
    expect(resolved.resolvedOutages).toBe(before.resolvedOutages + 1);
  });

  test('the workload lists every active Assignee, with an unavailable one marked', async ({ request }) => {
    const admin = bearer(await loginAs(request, users.admin, '10.101.6.1'));

    const { workload } = await dashboard(request, admin);
    const names = workload.map((item) => item.fullName);

    expect(names).toEqual(expect.arrayContaining(['Sam Assignee', 'Neha Assignee', 'Omar Assignee']));
    expect(names).not.toContain('Admin');
    expect(workload.find((item) => item.fullName === 'Lena Unavailable')?.isAvailable).toBe(false);
    for (const person of workload) {
      expect(person.overdue).toBeLessThanOrEqual(person.open);
    }
  });

  test('the volume report defaults to the last 30 days with one point per day', async ({ request }) => {
    const admin = bearer(await loginAs(request, users.admin, '10.101.7.1'));
    await raiseAssigned(request, '10.101.7');

    const response = await volumes(request, admin);
    expect(response.status()).toBe(200);
    const report = (await response.json()) as VolumeView;

    expect(report.granularity).toBe('Day');
    expect(report.to).toBe(today());
    expect(report.points).toHaveLength(30);
    expect(report.points[29].periodStart).toBe(today());
    expect(report.points[29].created).toBeGreaterThanOrEqual(1);
    expect(report.points.reduce((sum, point) => sum + point.created, 0)).toBe(report.created);
    expect(report.bySubCategory.reduce((sum, item) => sum + item.created, 0)).toBe(report.created);
    expect(report.bySubCategory.find((item) => item.name === 'Hardware')).toBeDefined();
  });

  test('the volume report carries the stretch of equal length just before the range, for comparison', async ({ request }) => {
    const admin = bearer(await loginAs(request, users.admin, '10.101.7.3'));

    const report = (await (await volumes(request, admin, '?from=2026-12-01&to=2026-12-10')).json()) as VolumeView;

    expect(report.previous.to).toBe('2026-11-30');
    expect(report.previous.from).toBe('2026-11-21');
    expect(report.previous.created).toBeGreaterThanOrEqual(0);
    for (const percent of [report.slaMetPercent, report.previous.slaMetPercent, report.completionPercent]) {
      if (percent !== null) {
        expect(percent).toBeGreaterThanOrEqual(0);
        expect(percent).toBeLessThanOrEqual(100);
      }
    }
    expect(report.satisfactionCount).toBeGreaterThanOrEqual(0);
  });

  test('a range in the past is empty with no completion rate, and a week range groups by Monday', async ({ request }) => {
    const admin = bearer(await loginAs(request, users.admin, '10.101.8.1'));

    const empty = (await (await volumes(request, admin, '?from=2020-01-01&to=2020-01-10')).json()) as VolumeView;
    expect(empty.created).toBe(0);
    expect(empty.completionPercent).toBeNull();
    expect(empty.slaMetPercent).toBeNull();
    expect(empty.satisfactionAverage).toBeNull();
    expect(empty.satisfactionCount).toBe(0);
    expect(empty.previous).toMatchObject({
      from: '2019-12-22',
      to: '2019-12-31',
      created: 0,
      resolved: 0,
      completionPercent: null,
      slaMetPercent: null,
      satisfactionCount: 0,
    });
    expect(empty.points).toHaveLength(10);
    expect(empty.bySubCategory).toHaveLength(0);

    const weekly = (await (await volumes(request, admin, '?from=2026-12-09&to=2026-12-20&granularity=Week')).json()) as VolumeView;
    expect(weekly.points.map((point) => point.periodStart)).toEqual(['2026-12-07', '2026-12-14']);
  });

  test('a bad range or granularity is refused with a clear 400', async ({ request }) => {
    const admin = bearer(await loginAs(request, users.admin, '10.101.9.1'));

    const backwards = await volumes(request, admin, '?from=2026-12-10&to=2026-12-01');
    expect(backwards.status()).toBe(400);
    expect((await backwards.json()).errors.to).toBeTruthy();

    const tooLong = await volumes(request, admin, '?from=2024-01-01&to=2026-12-01');
    expect(tooLong.status()).toBe(400);
    expect((await tooLong.json()).errors.to).toBeTruthy();

    expect((await volumes(request, admin, '?granularity=Month')).status()).toBe(400);
    expect((await volumes(request, admin, '?from=not-a-date')).status()).toBe(400);
  });

  test('the Open, At risk, Reopened, Approval-waiting and Requester-replied views are Admin-only like the rest of the list', async ({ request }) => {
    const requester = bearer(await loginAs(request, users.requester, '10.101.10.1'));

    for (const view of ['Open', 'AtRisk', 'Reopened', 'ApprovalWaitingTooLong', 'RequesterReplied']) {
      expect((await request.get(`${apiUrl}/api/requests/all?view=${view}`, { headers: requester })).status()).toBe(403);
    }
  });
});
