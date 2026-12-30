import { expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, assigneeCredentials, users } from '../support/env';
import { changeStatus, getRequest, raiseAssigned } from '../support/workflow';

interface AssignedItem {
  id: number;
  reference: string;
  priority: string;
  status: string;
  requesterName: string;
  sla: { state: string };
  requesterReplied: boolean;
}

test.describe('the assigned requests list', () => {
  test('only an Assignee may read it; Requester and Admin get 403, anonymous gets 401', async ({ request }) => {
    const requester = bearer(await loginAs(request, users.requester, '10.91.1.1'));
    const admin = bearer(await loginAs(request, users.admin, '10.91.1.2'));

    for (const path of ['assigned', 'assigned/summary']) {
      expect((await request.get(`${apiUrl}/api/requests/${path}`)).status()).toBe(401);
      expect((await request.get(`${apiUrl}/api/requests/${path}`, { headers: requester })).status()).toBe(403);
      expect((await request.get(`${apiUrl}/api/requests/${path}`, { headers: admin })).status()).toBe(403);
    }
  });

  test('it lists the Assignee\'s open requests, most urgent first, and drops resolved ones by default', async ({ request }) => {
    const urgent = await raiseAssigned(request, '10.91.2', 'outage');
    const assigneeLogin = assigneeCredentials(urgent.assigneeName);
    const headers = bearer(await loginAs(request, assigneeLogin, '10.91.2.9'));

    const list = async (query: string) => {
      const response = await request.get(`${apiUrl}/api/requests/assigned?${query}`, { headers });
      expect(response.status()).toBe(200);
      return (await response.json()) as { items: AssignedItem[]; totalCount: number };
    };

    const open = await list('pageSize=50&sort=Urgency&descending=false');
    expect(open.items.every((item) => item.status !== 'Resolved')).toBe(true);

    const rank = { Critical: 1, High: 2, Medium: 3, Low: 4 } as Record<string, number>;
    const priorities = open.items.map((item) => rank[item.priority]);
    expect(priorities, 'sorted by urgency by default').toEqual([...priorities].sort((a, b) => a - b));

    const reference = (await getRequest(request, urgent.assignee, urgent.id)).reference;
    const found = await list(`search=${reference}`);
    expect(found.items).toHaveLength(1);
    expect(found.items[0]).toMatchObject({ requesterName: 'Ravi Requester', priority: 'High' });
    expect(['OnTrack', 'AtRisk']).toContain(found.items[0].sla.state);

    // Work it to Resolved: it leaves the default list and appears under the Resolved filter.
    expect((await changeStatus(request, headers, urgent.id, { toStatus: 'InProgress' })).status()).toBe(200);
    expect((await changeStatus(request, headers, urgent.id, { toStatus: 'Resolved', comment: 'Restarted the mail relay.' })).status()).toBe(200);
    expect((await list(`search=${reference}`)).items).toHaveLength(0);
    expect((await list(`search=${reference}&status=Resolved`)).items).toHaveLength(1);
  });

  test('the summary counts open, at-risk, on-hold and recently resolved requests', async ({ request }) => {
    const s = await raiseAssigned(request, '10.91.3');
    const headers = bearer(await loginAs(request, assigneeCredentials(s.assigneeName), '10.91.3.9'));
    const summary = async () => (await (await request.get(`${apiUrl}/api/requests/assigned/summary`, { headers })).json()) as Record<string, number>;

    const before = await summary();
    expect((await changeStatus(request, headers, s.id, { toStatus: 'InProgress' })).status()).toBe(200);
    expect((await changeStatus(request, headers, s.id, { toStatus: 'BlockedWaitingForApproval', holdReason: 'ThirdParty' })).status()).toBe(200);
    expect((await summary()).onHold).toBe(before.onHold + 1);

    expect((await changeStatus(request, headers, s.id, { toStatus: 'InProgress' })).status()).toBe(200);
    expect((await changeStatus(request, headers, s.id, { toStatus: 'Resolved', comment: 'Done.' })).status()).toBe(200);
    const after = await summary();
    expect(after.resolvedThisWeek).toBe(before.resolvedThisWeek + 1);
    expect(after.open).toBe(before.open - 1);
  });

  test('the summary tells the Assignee whether new requests come to them, and follows what the Admin sets', async ({ request }) => {
    const s = await raiseAssigned(request, '10.91.8');
    const lena = bearer(await loginAs(request, users.unavailableAssignee, '10.91.8.9'));
    const availability = async (headers: Record<string, string>) =>
      (await (await request.get(`${apiUrl}/api/requests/assigned/summary`, { headers })).json()) as { isAvailable: boolean; subCategories: string[] };
    const setLena = async (isAvailable: boolean) => {
      const routing = (await (await request.get(`${apiUrl}/api/admin/routing`, { headers: s.admin })).json()) as {
        assignees: { id: number; email: string; subCategoryIds: number[] }[];
      };
      const { id, subCategoryIds } = routing.assignees.find((item) => item.email === users.unavailableAssignee.email)!;
      const saved = await request.put(`${apiUrl}/api/admin/routing`, { headers: s.admin, data: { assignees: [{ id, isAvailable, subCategoryIds }] } });
      expect(saved.status(), await saved.text()).toBe(200);
    };

    // The request was assigned automatically, so this Assignee is available and handles its sub-category.
    const own = await availability(s.assignee);
    expect(own.isAvailable).toBe(true);
    expect(own.subCategories).toContain('Hardware');

    expect((await availability(lena)).isAvailable).toBe(false);
    try {
      await setLena(true);
      expect((await availability(lena)).isAvailable).toBe(true);
    } finally {
      await setLena(false);
    }

    expect((await availability(lena)).isAvailable).toBe(false);
  });

  test('a reply to a question on hold is flagged, listed and counted, and another question clears it', async ({ request }) => {
    const s = await raiseAssigned(request, '10.91.5');
    const reference = (await getRequest(request, s.assignee, s.id)).reference;
    const comment = async (headers: Record<string, string>, body: string, isInternal = false) =>
      expect((await request.post(`${apiUrl}/api/requests/${s.id}/comments`, { headers, data: { body, isInternal } })).status()).toBe(201);
    const replied = async () => {
      const response = await request.get(`${apiUrl}/api/requests/assigned?view=RequesterReplied&search=${reference}`, { headers: s.assignee });
      expect(response.status()).toBe(200);
      return ((await response.json()) as { items: AssignedItem[] }).items;
    };
    const count = async () =>
      ((await (await request.get(`${apiUrl}/api/requests/assigned/summary`, { headers: s.assignee })).json()) as { requesterReplied: number }).requesterReplied;
    const before = await count();

    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' })).status()).toBe(200);
    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'BlockedWaitingForApproval', holdReason: 'Information', comment: 'Which dock?' })).status()).toBe(200);
    expect(await replied()).toHaveLength(0);

    await comment(s.requester, 'It is a Dell WD19.');
    await comment(s.assignee, 'Check the vendor page.', true);
    expect(await replied()).toMatchObject([{ id: s.id, status: 'BlockedWaitingForApproval', requesterReplied: true }]);
    expect(await count()).toBe(before + 1);

    await comment(s.assignee, 'And the serial number?');
    expect(await replied()).toHaveLength(0);
    expect(await count()).toBe(before);
  });

  test('each quick view lists what its count says, and an unknown view is refused', async ({ request }) => {
    const s = await raiseAssigned(request, '10.91.6');
    const get = (path: string) => request.get(`${apiUrl}/api/requests/assigned${path}`, { headers: s.assignee });
    const summary = (await (await get('/summary')).json()) as Record<string, number>;

    for (const [query, key] of [
      ['view=All', 'total'],
      ['view=Open', 'open'],
      ['view=AtRisk', 'atRisk'],
      ['view=Overdue', 'overdue'],
      ['view=RequesterReplied', 'requesterReplied'],
      ['status=New', 'new'],
      ['status=InProgress', 'inProgress'],
      ['status=BlockedWaitingForApproval', 'onHold'],
      ['status=Resolved', 'resolved'],
    ]) {
      const response = await get(`?${query}`);
      expect(response.status(), query).toBe(200);
      expect(((await response.json()) as { totalCount: number }).totalCount, query).toBe(summary[key]);
    }

    expect((await get('?view=Unassigned')).status()).toBe(400);
  });

  test('the request detail serves the priority options the Assignee may pick', async ({ request }) => {
    const s = await raiseAssigned(request, '10.91.4', 'outage');
    const detail = (await getRequest(request, s.assignee, s.id)) as unknown as { priorityOptions: { priority: string; slaTargetMinutes: number }[] };
    expect(detail.priorityOptions).toEqual([{ priority: 'Critical', slaTargetMinutes: 240 }]);

    const asRequester = (await getRequest(request, s.requester, s.id)) as unknown as { priorityOptions: unknown[] };
    expect(asRequester.priorityOptions).toEqual([]);
  });
});
