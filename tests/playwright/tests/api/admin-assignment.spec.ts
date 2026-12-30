import { APIRequestContext, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { SubCategory } from '../support/data';
import { apiUrl, assigneeCredentials, assigneeNames, users } from '../support/env';
import { mailsTo, waitForMail } from '../support/mail';
import { changeStatus, getRequest, raiseAssigned } from '../support/workflow';

interface RoutingAssignee {
  id: number;
  fullName: string;
  isAvailable: boolean;
  openRequests: number;
  subCategoryIds: number[];
}

interface Routing {
  assignees: RoutingAssignee[];
  subCategories: { id: number; name: string }[];
}

async function getRouting(request: APIRequestContext, headers: Record<string, string>): Promise<Routing> {
  const response = await request.get(`${apiUrl}/api/admin/routing`, { headers });
  expect(response.status()).toBe(200);
  return (await response.json()) as Routing;
}

function putRouting(request: APIRequestContext, headers: Record<string, string>, routing: Routing, isAvailable?: boolean) {
  return request.put(`${apiUrl}/api/admin/routing`, {
    headers,
    data: {
      assignees: routing.assignees.map((item) => ({
        id: item.id,
        isAvailable: isAvailable ?? item.isAvailable,
        subCategoryIds: item.subCategoryIds,
      })),
    },
  });
}

test.describe('assignee routing', () => {
  test('only an Admin may read or change it', async ({ request }) => {
    const requester = bearer(await loginAs(request, users.requester, '10.94.1.1'));
    const assignee = bearer(await loginAs(request, users.assignee, '10.94.1.2'));

    expect((await request.get(`${apiUrl}/api/admin/routing`)).status()).toBe(401);
    for (const headers of [requester, assignee]) {
      expect((await request.get(`${apiUrl}/api/admin/routing`, { headers })).status()).toBe(403);
      expect((await request.put(`${apiUrl}/api/admin/routing`, { headers, data: { assignees: [] } })).status()).toBe(403);
    }
  });

  test('the Admin sees every Assignee with workload, availability and links, and every sub-category', async ({ request }) => {
    const admin = bearer(await loginAs(request, users.admin, '10.94.2.1'));
    const routing = await getRouting(request, admin);

    // The test reset adds one more, unavailable Assignee (Lena) for the auto-assignment tests.
    expect(routing.assignees.map((item) => item.fullName)).toEqual(expect.arrayContaining([...assigneeNames]));
    expect(routing.assignees.find((item) => item.fullName === 'Lena Unavailable')?.isAvailable).toBe(false);
    expect(routing.subCategories).toHaveLength(9);
    for (const item of routing.assignees.filter((person) => assigneeNames.includes(person.fullName as never))) {
      expect(item.isAvailable).toBe(true);
      expect(item.subCategoryIds.length).toBeGreaterThan(0);
    }
  });

  test('saving validates the people and sub-categories and changes nothing on a bad request', async ({ request }) => {
    const admin = bearer(await loginAs(request, users.admin, '10.94.3.1'));
    const routing = await getRouting(request, admin);
    const sam = routing.assignees.find((item) => item.fullName === 'Sam Assignee')!;

    const unknownSubCategory = await request.put(`${apiUrl}/api/admin/routing`, {
      headers: admin,
      data: { assignees: [{ id: sam.id, isAvailable: false, subCategoryIds: [999] }] },
    });
    expect(unknownSubCategory.status()).toBe(400);

    const notAnAssignee = await request.put(`${apiUrl}/api/admin/routing`, {
      headers: admin,
      data: { assignees: [{ id: 1, isAvailable: true, subCategoryIds: [] }] },
    });
    expect(notAnAssignee.status()).toBe(400);

    const after = await getRouting(request, admin);
    expect(after.assignees.find((item) => item.id === sam.id)!.isAvailable).toBe(true);
  });

  test('a part that is left out of a change stays as it is, and a change has to have one', async ({ request }) => {
    const admin = bearer(await loginAs(request, users.admin, '10.94.3.2'));
    const sam = (await getRouting(request, admin)).assignees.find((item) => item.fullName === 'Sam Assignee')!;
    const save = (change: object) => request.put(`${apiUrl}/api/admin/routing`, { headers: admin, data: { assignees: [{ id: sam.id, ...change }] } });
    const now = async () => (await getRouting(request, admin)).assignees.find((item) => item.id === sam.id)!;

    try {
      expect((await save({ isAvailable: false })).status()).toBe(200);
      expect(await now()).toMatchObject({ isAvailable: false, subCategoryIds: sam.subCategoryIds });
      expect((await save({ subCategoryIds: sam.subCategoryIds.slice(1) })).status()).toBe(200);
      expect(await now()).toMatchObject({ isAvailable: false, subCategoryIds: sam.subCategoryIds.slice(1) });
      expect((await save({})).status()).toBe(400);
    } finally {
      expect((await save({ isAvailable: true, subCategoryIds: sam.subCategoryIds })).status()).toBe(200);
    }
  });

  test('with nobody available a new request stays New and unassigned, the Admin is emailed, and the Admin assigns it', async ({ request }) => {
    const admin = bearer(await loginAs(request, users.admin, '10.94.4.1'));
    const requester = bearer(await loginAs(request, users.requester, '10.94.4.2'));
    const original = await getRouting(request, admin);

    try {
      expect((await putRouting(request, admin, original, false)).status()).toBe(200);

      const created = await request.post(`${apiUrl}/api/requests`, {
        headers: requester,
        data: { title: 'Printer jams', description: 'The floor printer jams on every page.', subCategoryId: SubCategory.Printer, assetTag: 'PR-0007', deviceType: 'Printer' },
      });
      expect(created.status()).toBe(201);
      const body = (await created.json()) as { id: number; reference: string; assigneeName: string | null; status: string };
      expect(body.assigneeName).toBeNull();
      expect(body.status).toBe('New');

      const alert = await waitForMail(request, users.admin.email, body.reference);
      expect(alert.map((mail) => mail.subject)).toEqual([`[${body.reference}] No Assignee is available`]);

      // The Admin picks Neha even though she is marked unavailable.
      const neha = original.assignees.find((item) => item.fullName === 'Neha Assignee')!;
      const detail = await getRequest(request, admin, body.id);
      expect(detail.actions).toContain('Assign');

      const assigned = await request.post(`${apiUrl}/api/requests/${body.id}/assign`, {
        headers: admin,
        data: { assigneeId: neha.id, rowVersion: detail.rowVersion },
      });
      expect(assigned.status()).toBe(200);
      expect((await assigned.json()).assigneeName).toBe('Neha Assignee');

      expect((await waitForMail(request, 'neha.assignee@helpdesk.local', body.reference)).map((mail) => mail.subject)).toEqual([
        `[${body.reference}] A request was assigned to you`,
      ]);
      expect((await waitForMail(request, users.requester.email, body.reference, 2)).map((mail) => mail.subject)).toContain(
        `[${body.reference}] Your request was assigned`,
      );

      const neha_token = bearer(await loginAs(request, assigneeCredentials('Neha Assignee'), '10.94.4.3'));
      expect((await changeStatus(request, neha_token, body.id, { toStatus: 'InProgress' })).status()).toBe(200);
    } finally {
      expect((await putRouting(request, admin, original)).status()).toBe(200);
    }
  });
});

test.describe('assigning a request by hand', () => {
  test('an Admin reassigns: history keeps old and new, the old Assignee loses sight of it, the new one gets it', async ({ request }) => {
    const s = await raiseAssigned(request, '10.94.5');
    const routing = await getRouting(request, s.admin);
    const target = routing.assignees.find((item) => item.fullName !== s.assigneeName && assigneeNames.includes(item.fullName as never))!;
    const detail = await getRequest(request, s.admin, s.id);

    const response = await request.post(`${apiUrl}/api/requests/${s.id}/assign`, {
      headers: s.admin,
      data: { assigneeId: target.id, rowVersion: detail.rowVersion },
    });
    expect(response.status()).toBe(200);
    expect((await response.json()).assigneeName).toBe(target.fullName);

    const history = (await (await request.get(`${apiUrl}/api/requests/${s.id}/history`, { headers: s.admin })).json()) as {
      eventType: string;
      oldValue: string | null;
      newValue: string;
      actorName: string;
    }[];
    const last = history.filter((entry) => entry.eventType === 'Assigned').at(-1)!;
    expect(last).toMatchObject({ oldValue: s.assigneeName, newValue: target.fullName, actorName: 'Asha Admin' });

    expect((await request.get(`${apiUrl}/api/requests/${s.id}`, { headers: s.assignee })).status()).toBe(404);
    const newToken = bearer(await loginAs(request, assigneeCredentials(target.fullName), '10.94.5.9'));
    expect((await request.get(`${apiUrl}/api/requests/${s.id}`, { headers: newToken })).status()).toBe(200);
  });

  test('nobody but an Admin may assign, and the rules are enforced', async ({ request }) => {
    const s = await raiseAssigned(request, '10.94.6');
    const routing = await getRouting(request, s.admin);
    const other = routing.assignees.find((item) => item.fullName !== s.assigneeName && assigneeNames.includes(item.fullName as never))!;
    const assign = (headers: Record<string, string>, assigneeId: number) =>
      request.post(`${apiUrl}/api/requests/${s.id}/assign`, { headers, data: { assigneeId } });

    expect((await assign(s.requester, other.id)).status(), 'the requester of this very request').toBe(403);
    expect((await assign(s.assignee, other.id)).status(), 'the current Assignee').toBe(403);
    const stranger = bearer(await loginAs(request, users.otherRequester, '10.94.6.9'));
    expect((await assign(stranger, other.id)).status(), 'another requester').toBe(404);

    const notAssignee = await assign(s.admin, 1);
    expect(notAssignee.status()).toBe(400);
    expect(Object.keys((await notAssignee.json()).errors)).toEqual(['assigneeId']);

    const current = routing.assignees.find((item) => item.fullName === s.assigneeName)!;
    expect((await assign(s.admin, current.id)).status(), 'already assigned to them').toBe(400);

    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' })).status()).toBe(200);
    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'Resolved', comment: 'Done.' })).status()).toBe(200);
    expect((await assign(s.admin, other.id)).status(), 'a resolved request').toBe(409);

    const detail = await getRequest(request, s.admin, s.id);
    expect(detail.actions).not.toContain('Assign');
  });

  test('a stale screen is refused with 409', async ({ request }) => {
    const s = await raiseAssigned(request, '10.94.7');
    const routing = await getRouting(request, s.admin);
    const other = routing.assignees.find((item) => item.fullName !== s.assigneeName && assigneeNames.includes(item.fullName as never))!;
    const stale = (await getRequest(request, s.admin, s.id)).rowVersion;
    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' })).status()).toBe(200);

    const response = await request.post(`${apiUrl}/api/requests/${s.id}/assign`, { headers: s.admin, data: { assigneeId: other.id, rowVersion: stale } });

    expect(response.status()).toBe(409);
    expect((await mailsTo(request, `${other.fullName.split(' ')[0].toLowerCase()}.assignee@helpdesk.local`, (await getRequest(request, s.admin, s.id)).reference)).length).toBe(0);
  });
});
