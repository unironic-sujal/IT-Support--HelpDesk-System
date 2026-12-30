import { expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { SubCategory, validHardwareRequest } from '../support/data';
import { apiUrl, users } from '../support/env';
import { changeStatus, raiseAssigned } from '../support/workflow';

let admin: Record<string, string>;
const tag = `allcheck${Date.now()}`;
const created: { id: number; assigneeName: string }[] = [];

interface Row {
  id: number;
  reference: string;
  title: string;
  requesterName: string;
  status: string;
  holdReason: string | null;
  assigneeId: number | null;
  assigneeName: string | null;
  isOverdue: boolean;
  requesterReplied: boolean;
}

test.beforeAll(async ({ playwright }) => {
  const request = await playwright.request.newContext();
  const requester = bearer(await loginAs(request, users.otherRequester, '10.97.0.1'));
  admin = bearer(await loginAs(request, users.admin, '10.97.0.2'));

  const bodies = [
    validHardwareRequest(`${tag} laptop`),
    { title: `${tag} outage`, description: 'Nobody in the office can send mail.', subCategoryId: SubCategory.Outage },
  ];
  for (const body of bodies) {
    const response = await request.post(`${apiUrl}/api/requests`, { headers: requester, data: body });
    expect(response.status()).toBe(201);
    const item = await response.json();
    created.push({ id: item.id, assigneeName: item.assigneeName });
  }
  await request.dispose();
});

test.describe('Admin all requests', () => {
  test('only an Admin may read the list or its summary', async ({ request }) => {
    const requester = bearer(await loginAs(request, users.requester, '10.97.1.1'));
    const assignee = bearer(await loginAs(request, users.assignee, '10.97.1.2'));

    for (const path of ['/api/requests/all', '/api/requests/all/summary']) {
      expect((await request.get(`${apiUrl}${path}`)).status()).toBe(401);
      expect((await request.get(`${apiUrl}${path}`, { headers: requester })).status()).toBe(403);
      expect((await request.get(`${apiUrl}${path}`, { headers: assignee })).status()).toBe(403);
    }
  });

  test('lists every requester\'s requests with the requester and the assignee', async ({ request }) => {
    const response = await request.get(`${apiUrl}/api/requests/all?search=${tag}&sort=Created&descending=false`, { headers: admin });
    expect(response.status()).toBe(200);
    const page = await response.json();

    expect(page.totalCount).toBe(2);
    const items = page.items as Row[];
    expect(items.map((item) => item.id)).toEqual(created.map((item) => item.id));
    for (const [index, item] of items.entries()) {
      expect(item.requesterName).toBe('Priya Requester');
      expect(item.assigneeName).toBe(created[index].assigneeName);
      expect(item.assigneeId).not.toBeNull();
      expect(item.isOverdue).toBe(false);
    }
  });

  test('filters by the assignee and combines it with the shared filters', async ({ request }) => {
    const all = (await (await request.get(`${apiUrl}/api/requests/all?search=${tag}`, { headers: admin })).json()).items as Row[];
    const target = all[0];

    const byAssignee = await (
      await request.get(`${apiUrl}/api/requests/all?search=${tag}&assigneeId=${target.assigneeId}`, { headers: admin })
    ).json();
    expect(byAssignee.items.length).toBeGreaterThan(0);
    expect((byAssignee.items as Row[]).every((item) => item.assigneeId === target.assigneeId)).toBe(true);

    const none = await (
      await request.get(`${apiUrl}/api/requests/all?search=${tag}&assigneeId=${target.assigneeId}&status=Resolved`, { headers: admin })
    ).json();
    expect(none.totalCount).toBe(0);
  });

  test('every quick view returns only what it promises and matches the summary', async ({ request }) => {
    const summary = await (await request.get(`${apiUrl}/api/requests/all/summary`, { headers: admin })).json();
    expect(Object.keys(summary).sort()).toEqual(['all', 'approvalWaitingTooLong', 'atRisk', 'open', 'overdue', 'reassignAsked', 'reopened', 'requesterReplied', 'resolved', 'unassigned', 'waitingForApproval']);
    expect(summary.all).toBeGreaterThanOrEqual(2);

    const counts: Record<string, string> = {
      All: 'all',
      Open: 'open',
      Unassigned: 'unassigned',
      WaitingForApproval: 'waitingForApproval',
      ApprovalWaitingTooLong: 'approvalWaitingTooLong',
      AtRisk: 'atRisk',
      Overdue: 'overdue',
      Reopened: 'reopened',
      ReassignAsked: 'reassignAsked',
      RequesterReplied: 'requesterReplied',
    };
    for (const [view, key] of Object.entries(counts)) {
      const page = await (await request.get(`${apiUrl}/api/requests/all?view=${view}&pageSize=50`, { headers: admin })).json();
      expect(page.totalCount, view).toBe(summary[key]);

      for (const item of page.items as Row[]) {
        if (view === 'Unassigned') {
          expect(item.assigneeId).toBeNull();
          expect(item.status).not.toBe('Resolved');
        }
        if (view === 'WaitingForApproval') {
          expect(item.status).toBe('BlockedWaitingForApproval');
          expect(item.holdReason).toBe('Approval');
        }
        if (view === 'Open' || view === 'AtRisk') {
          expect(item.status).not.toBe('Resolved');
        }
        if (view === 'AtRisk') {
          expect(item.isOverdue).toBe(false);
        }
        if (view === 'RequesterReplied') {
          expect(item).toMatchObject({ status: 'BlockedWaitingForApproval', holdReason: 'Information', requesterReplied: true });
        }
        if (view === 'Overdue') {
          expect(item.isOverdue).toBe(true);
        }
      }
    }
  });

  test('a hold the Requester has answered is listed, marked and narrowed, until support writes again', async ({ request }) => {
    const s = await raiseAssigned(request, '10.97.2');
    const comment = async (headers: Record<string, string>, body: string) =>
      expect((await request.post(`${apiUrl}/api/requests/${s.id}/comments`, { headers, data: { body, isInternal: false } })).status()).toBe(201);
    const rows = async (query = '') => {
      const response = await request.get(`${apiUrl}/api/requests/all?view=RequesterReplied&pageSize=50&sort=Created&descending=true${query}`, { headers: s.admin });
      expect(response.status()).toBe(200);
      return ((await response.json()).items as Row[]).filter((item) => item.id === s.id);
    };

    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' })).status()).toBe(200);
    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'BlockedWaitingForApproval', holdReason: 'Information', comment: 'Which dock?' })).status()).toBe(200);
    expect(await rows()).toHaveLength(0);

    await comment(s.requester, 'It is a Dell WD19.');
    const [answered] = await rows();
    expect(answered).toMatchObject({ requesterReplied: true, assigneeName: s.assigneeName });
    expect(await rows(`&assigneeId=${answered.assigneeId}&status=BlockedWaitingForApproval&search=${answered.reference}`)).toHaveLength(1);
    expect(await rows('&status=New')).toHaveLength(0);

    await comment(s.assignee, 'And the serial number?');
    expect(await rows()).toHaveLength(0);
  });

  test('refuses a view or an assignee that makes no sense', async ({ request }) => {
    for (const query of ['view=Everything', 'assigneeId=0', 'assigneeId=abc', 'page=0']) {
      const response = await request.get(`${apiUrl}/api/requests/all?${query}`, { headers: admin });
      expect(response.status(), query).toBe(400);
    }
  });
});
