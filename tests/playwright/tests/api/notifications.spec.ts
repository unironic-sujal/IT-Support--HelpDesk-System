import { APIRequestContext, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { SubCategory } from '../support/data';
import { apiUrl, users } from '../support/env';
import { changeStatus, raiseAssigned } from '../support/workflow';

interface Line {
  id: number;
  type: string;
  title: string;
  body: string | null;
  requestId: number | null;
  reference: string | null;
  requestTitle: string | null;
  createdAt: string;
  isRead: boolean;
}

interface LinePage {
  items: Line[];
  page: number;
  pageSize: number;
  totalCount: number;
}

type Headers = Record<string, string>;

const base = `${apiUrl}/api/notifications`;

async function bell(request: APIRequestContext, headers: Headers, query: Record<string, string | number | boolean> = {}): Promise<LinePage> {
  const response = await request.get(base, { headers, params: { pageSize: 50, ...query } });
  expect(response.status(), await response.text()).toBe(200);
  return (await response.json()) as LinePage;
}

/** The lines a person has about one request, oldest first. */
async function about(request: APIRequestContext, headers: Headers, requestId: number): Promise<Line[]> {
  return (await bell(request, headers)).items.filter((item) => item.requestId === requestId).reverse();
}

async function unread(request: APIRequestContext, headers: Headers): Promise<number> {
  const response = await request.get(`${base}/unread-count`, { headers });
  expect(response.status()).toBe(200);
  return ((await response.json()) as { count: number }).count;
}

const comment = (request: APIRequestContext, headers: Headers, id: number, body: string, isInternal = false) =>
  request.post(`${apiUrl}/api/requests/${id}/comments`, { headers, data: { body, isInternal } });

test.describe('The notification bell: who is told', () => {
  test('a new request tells its Assignee, who is told once, and not the Requester who raised it', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.105.60');

    const told = await about(request, scenario.assignee, scenario.id);
    expect(told).toHaveLength(1);
    expect(told[0]).toMatchObject({ type: 'Assigned', title: 'A request was assigned to you', isRead: false, requestId: scenario.id });
    expect(told[0].reference).toMatch(/^IT-\d{6}$/);
    expect(told[0].requestTitle).toContain('Workflow check');
    expect(await about(request, scenario.requester, scenario.id)).toHaveLength(0);
  });

  test('a status change tells the Requester and not the Assignee who made it; the resolution says so', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.105.61');
    const started = await changeStatus(request, scenario.assignee, scenario.id, { toStatus: 'InProgress' });
    expect(started.status()).toBe(200);

    const afterStart = await about(request, scenario.requester, scenario.id);
    expect(afterStart.map((item) => item.type)).toEqual(['StatusChanged']);
    expect(await about(request, scenario.assignee, scenario.id)).toHaveLength(1);

    const detail = (await (await request.get(`${apiUrl}/api/requests/${scenario.id}`, { headers: scenario.assignee })).json()) as { rowVersion: string };
    const resolved = await changeStatus(request, scenario.assignee, scenario.id, { toStatus: 'Resolved', comment: 'Replaced the battery.', rowVersion: detail.rowVersion });
    expect(resolved.status(), await resolved.text()).toBe(200);

    const lines = await about(request, scenario.requester, scenario.id);
    expect(lines.map((item) => item.title)).toEqual(['The status of a request changed', 'Your request was resolved']);
  });

  test('a question from support tells the Requester that support is waiting for a reply', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.105.82');
    expect((await changeStatus(request, scenario.assignee, scenario.id, { toStatus: 'InProgress' })).status()).toBe(200);

    const asked = await changeStatus(request, scenario.assignee, scenario.id, {
      toStatus: 'BlockedWaitingForApproval',
      holdReason: 'Information',
      comment: 'Which laptop model is it?',
    });
    expect(asked.status(), await asked.text()).toBe(200);

    const lines = await about(request, scenario.requester, scenario.id);
    const needed = lines.filter((item) => item.type === 'ReplyNeeded');
    expect(needed).toHaveLength(1);
    expect(needed[0]).toMatchObject({ title: 'Support is waiting for your reply', requestId: scenario.id, isRead: false });
    expect(lines.filter((item) => item.type === 'StatusChanged')).toHaveLength(1);
  });

  test('comments tell the other side, an internal note never tells the Requester', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.105.62');

    expect((await comment(request, scenario.requester, scenario.id, 'Any news?')).status()).toBe(201);
    const toAssignee = (await about(request, scenario.assignee, scenario.id)).filter((item) => item.type === 'CommentAdded');
    expect(toAssignee).toHaveLength(1);
    expect(toAssignee[0]).toMatchObject({ title: 'Ravi Requester replied', body: 'Any news?' });

    expect((await comment(request, scenario.assignee, scenario.id, 'Looking at it now.')).status()).toBe(201);
    const toRequester = await about(request, scenario.requester, scenario.id);
    expect(toRequester.map((item) => item.type)).toEqual(['CommentAdded']);
    expect(toRequester[0].body).toBe('Looking at it now.');

    expect((await comment(request, scenario.admin, scenario.id, 'Check the warranty first.', true)).status()).toBe(201);
    expect((await about(request, scenario.requester, scenario.id)).map((item) => item.body)).not.toContain('Check the warranty first.');
    const assigneeNotes = (await about(request, scenario.assignee, scenario.id)).filter((item) => item.title.endsWith('added an internal note'));
    expect(assigneeNotes).toHaveLength(1);
    expect(assigneeNotes[0].title).toBe('Asha Admin added an internal note');
  });

  test('an approval tells the approver, and the decision tells the Requester', async ({ request }) => {
    const requester = bearer(await loginAs(request, users.requester, '10.105.63.1'));
    const manager = bearer(await loginAs(request, users.manager, '10.105.63.2'));
    const start = new Date(Date.now() + 7 * 86_400_000).toISOString().slice(0, 10);
    const created = await request.post(`${apiUrl}/api/requests`, {
      headers: requester,
      data: {
        title: `Notification VPN ${Date.now()}`,
        description: 'I need to work from the client site next quarter.',
        subCategoryId: SubCategory.Vpn,
        vpnStartDate: start,
        vpnDurationMonths: 3,
        vpnReason: 'Client project that needs the internal systems.',
      },
    });
    expect(created.status(), await created.text()).toBe(201);
    const { id } = (await created.json()) as { id: number };

    const asked = await about(request, manager, id);
    expect(asked.map((item) => item.type)).toEqual(['ApprovalRequested']);
    expect(asked[0].title).toBe('A request is waiting for your decision');
    expect(await about(request, requester, id)).toHaveLength(0);

    const approved = await request.post(`${apiUrl}/api/requests/${id}/approve`, { headers: manager, data: { reason: 'Fine for the project.' } });
    expect(approved.status(), await approved.text()).toBe(200);

    expect((await about(request, requester, id)).map((item) => item.title)).toEqual(['Your request was approved']);
    expect(await about(request, manager, id)).toHaveLength(1);
  });
});

test.describe('The notification bell: reading and privacy', () => {
  test('the list is newest first, pages, and can show only the unread; the count follows reading', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.105.64');
    await comment(request, scenario.requester, scenario.id, 'First.');
    await comment(request, scenario.requester, scenario.id, 'Second.');
    const before = await unread(request, scenario.assignee);

    const all = await bell(request, scenario.assignee, { pageSize: 10 });
    expect(all.totalCount).toBeGreaterThanOrEqual(3);
    const mine = all.items.filter((item) => item.requestId === scenario.id);
    expect(mine.map((item) => item.body ?? item.title).slice(0, 2)).toEqual(['Second.', 'First.']);
    const times = all.items.map((item) => new Date(item.createdAt).getTime());
    expect(times).toEqual([...times].sort((a, b) => b - a));

    const read = await request.post(`${base}/${mine[0].id}/read`, { headers: scenario.assignee });
    expect(read.status()).toBe(204);
    expect(await unread(request, scenario.assignee)).toBe(before - 1);
    const again = await request.post(`${base}/${mine[0].id}/read`, { headers: scenario.assignee });
    expect(again.status()).toBe(204);
    expect(await unread(request, scenario.assignee)).toBe(before - 1);

    const onlyUnread = await bell(request, scenario.assignee, { unreadOnly: true });
    expect(onlyUnread.items.every((item) => !item.isRead)).toBe(true);
    expect(onlyUnread.totalCount).toBe(before - 1);

    const page2 = await bell(request, scenario.assignee, { pageSize: 10, page: 2 });
    expect(page2.page).toBe(2);
    expect(page2.totalCount).toBe(all.totalCount);
  });

  test('mark all as read empties the count and says how many were marked', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.105.65');
    await comment(request, scenario.requester, scenario.id, 'Ping.');
    const waiting = await unread(request, scenario.assignee);
    expect(waiting).toBeGreaterThanOrEqual(2);

    const response = await request.post(`${base}/read-all`, { headers: scenario.assignee });

    expect(response.status()).toBe(200);
    expect(((await response.json()) as { marked: number }).marked).toBe(waiting);
    expect(await unread(request, scenario.assignee)).toBe(0);
    expect(((await (await request.post(`${base}/read-all`, { headers: scenario.assignee })).json()) as { marked: number }).marked).toBe(0);
  });

  test('nobody can see or change another person\'s lines', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.105.66');
    const stranger = bearer(await loginAs(request, users.otherRequester, '10.105.66.9'));
    const line = (await about(request, scenario.assignee, scenario.id))[0];

    expect((await bell(request, stranger)).items.map((item) => item.id)).not.toContain(line.id);
    const touch = await request.post(`${base}/${line.id}/read`, { headers: stranger });
    expect(touch.status()).toBe(404);
    expect((await about(request, scenario.assignee, scenario.id))[0].isRead).toBe(false);

    await request.post(`${base}/read-all`, { headers: stranger });
    expect((await about(request, scenario.assignee, scenario.id))[0].isRead).toBe(false);
    expect((await request.post(`${base}/999999999/read`, { headers: scenario.assignee })).status()).toBe(404);
  });

  test('refuses a bad page, a bad page size and a bad id, and needs a sign-in', async ({ request }) => {
    const admin = bearer(await loginAs(request, users.admin, '10.105.67.1'));

    const badQueries: Record<string, string | number | boolean>[] = [{ page: 0 }, { pageSize: 7 }, { unreadOnly: 'maybe' }];
    for (const query of badQueries) {
      expect((await request.get(base, { headers: admin, params: query })).status(), JSON.stringify(query)).toBe(400);
    }
    expect((await request.post(`${base}/abc/read`, { headers: admin })).status()).toBe(404);

    for (const [method, path] of [['GET', base], ['GET', `${base}/unread-count`], ['POST', `${base}/1/read`], ['POST', `${base}/read-all`]] as const) {
      const response = await request.fetch(path, { method });
      expect(response.status(), `${method} ${path}`).toBe(401);
    }
  });

  test('every role has a bell, and the answers are not cached', async ({ request }) => {
    for (const [index, credentials] of [users.requester, users.assignee, users.admin].entries()) {
      const headers = bearer(await loginAs(request, credentials, `10.105.68.${index + 1}`));
      const response = await request.get(`${base}/unread-count`, { headers });
      expect(response.status()).toBe(200);
      expect(response.headers()['cache-control']).toContain('no-store');
    }
  });
});
