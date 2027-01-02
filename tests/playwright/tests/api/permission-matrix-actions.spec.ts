import { APIRequestContext, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { validHardwareRequest } from '../support/data';
import { LOG, uploadFiles } from '../support/files';
import { apiUrl, assigneeCredentials, assigneeNames, users } from '../support/env';

/**
 * The permission matrix of the spec (section 4.4), run for every action on a request. Each case raises a fresh request,
 * so one case never changes what the next one sees. The actors are: nobody signed in, the Requester who owns the request,
 * another Requester, the Assignee it was given to, another Assignee, and an Admin.
 */
type Actor = 'anonymous' | 'requester' | 'otherRequester' | 'assignee' | 'otherAssignee' | 'admin';
const actors: Actor[] = ['anonymous', 'requester', 'otherRequester', 'assignee', 'otherAssignee', 'admin'];

interface Fixture {
  id: number;
  rowVersion: string;
  otherAssigneeId: number;
  tokens: Record<Actor, Record<string, string>>;
}

interface Row {
  name: string;
  run: (request: APIRequestContext, headers: Record<string, string>, fixture: Fixture) => Promise<number>;
  expected: Record<Actor, number>;
}

const post = (path: (f: Fixture) => string, body: (f: Fixture) => object): Row['run'] =>
  async (request, headers, f) => (await request.post(`${apiUrl}${path(f)}`, { headers, data: body(f) })).status();

const get = (path: (f: Fixture) => string): Row['run'] =>
  async (request, headers, f) => (await request.get(`${apiUrl}${path(f)}`, { headers })).status();

const rows: Row[] = [
  {
    name: 'read the request history',
    run: get((f) => `/api/requests/${f.id}/history`),
    expected: { anonymous: 401, requester: 200, otherRequester: 404, assignee: 200, otherAssignee: 404, admin: 200 },
  },
  {
    name: 'list the attachments',
    run: get((f) => `/api/requests/${f.id}/attachments`),
    expected: { anonymous: 401, requester: 200, otherRequester: 404, assignee: 200, otherAssignee: 404, admin: 200 },
  },
  {
    name: 'comment',
    run: post((f) => `/api/requests/${f.id}/comments`, () => ({ body: 'A comment from the matrix.', isInternal: false })),
    expected: { anonymous: 401, requester: 201, otherRequester: 404, assignee: 201, otherAssignee: 404, admin: 201 },
  },
  {
    name: 'add an internal note',
    run: post((f) => `/api/requests/${f.id}/comments`, () => ({ body: 'An internal note from the matrix.', isInternal: true })),
    expected: { anonymous: 401, requester: 403, otherRequester: 404, assignee: 201, otherAssignee: 404, admin: 201 },
  },
  {
    name: 'attach a file',
    run: async (request, headers, f) => (await uploadFiles(request, headers, f.id, [{ name: 'matrix.log', buffer: LOG, mimeType: 'text/plain' }])).status(),
    expected: { anonymous: 401, requester: 201, otherRequester: 404, assignee: 201, otherAssignee: 404, admin: 201 },
  },
  {
    name: 'change the status',
    run: post((f) => `/api/requests/${f.id}/status`, (f) => ({ toStatus: 'InProgress', holdReason: null, comment: null, rowVersion: f.rowVersion })),
    expected: { anonymous: 401, requester: 403, otherRequester: 404, assignee: 200, otherAssignee: 404, admin: 200 },
  },
  {
    name: 'change the priority',
    run: post((f) => `/api/requests/${f.id}/priority`, (f) => ({ priority: 'High', reason: 'Raised by the matrix.', rowVersion: f.rowVersion })),
    expected: { anonymous: 401, requester: 403, otherRequester: 404, assignee: 200, otherAssignee: 404, admin: 200 },
  },
  {
    name: 'assign to another Assignee',
    run: post((f) => `/api/requests/${f.id}/assign`, (f) => ({ assigneeId: f.otherAssigneeId, rowVersion: f.rowVersion })),
    expected: { anonymous: 401, requester: 403, otherRequester: 404, assignee: 403, otherAssignee: 404, admin: 200 },
  },
  {
    name: 'ask for it to be reassigned',
    run: post((f) => `/api/requests/${f.id}/reassign-ask`, (f) => ({ reason: 'Asked by the matrix.', rowVersion: f.rowVersion })),
    expected: { anonymous: 401, requester: 403, otherRequester: 404, assignee: 200, otherAssignee: 404, admin: 403 },
  },
  {
    // Nobody asked: who may take it back or decide is told so, everybody else is refused first.
    name: 'take back an ask to reassign that is not there',
    run: post((f) => `/api/requests/${f.id}/reassign-ask/withdraw`, (f) => ({ rowVersion: f.rowVersion })),
    expected: { anonymous: 401, requester: 403, otherRequester: 404, assignee: 409, otherAssignee: 404, admin: 403 },
  },
  {
    name: 'decline an ask to reassign that is not there',
    run: post((f) => `/api/requests/${f.id}/reassign-ask/decline`, (f) => ({ reason: 'Declined by the matrix.', rowVersion: f.rowVersion })),
    expected: { anonymous: 401, requester: 403, otherRequester: 404, assignee: 403, otherAssignee: 404, admin: 409 },
  },
  {
    // The request is not resolved, so the owner is allowed to ask but the answer is "not in that state", never a silent success.
    name: 'reopen a request that is not resolved',
    run: post((f) => `/api/requests/${f.id}/reopen`, (f) => ({ reason: 'Reopened by the matrix.', rowVersion: f.rowVersion })),
    expected: { anonymous: 401, requester: 409, otherRequester: 404, assignee: 403, otherAssignee: 404, admin: 409 },
  },
  {
    // The request is not resolved yet, so the owner is told it is too early; nobody else may rate it.
    name: 'rate a request that is not resolved',
    run: async (request, headers, f) => (await request.put(`${apiUrl}/api/requests/${f.id}/rating`, { headers, data: { score: 5, comment: null } })).status(),
    expected: { anonymous: 401, requester: 409, otherRequester: 404, assignee: 403, otherAssignee: 404, admin: 403 },
  },
  {
    // Nothing is waiting for approval here: nobody but the approver may decide, and an Admin is told there is nothing to decide.
    name: 'approve a request with no approval waiting',
    run: post((f) => `/api/requests/${f.id}/approve`, (f) => ({ reason: null, rowVersion: f.rowVersion })),
    expected: { anonymous: 401, requester: 403, otherRequester: 404, assignee: 404, otherAssignee: 404, admin: 409 },
  },
  {
    name: 'reject a request with no approval waiting',
    run: post((f) => `/api/requests/${f.id}/reject`, (f) => ({ reason: 'Rejected by the matrix.', rowVersion: f.rowVersion })),
    expected: { anonymous: 401, requester: 403, otherRequester: 404, assignee: 404, otherAssignee: 404, admin: 409 },
  },
];

let ipSeed = 0;

async function fixture(request: APIRequestContext): Promise<Fixture> {
  const ip = (n: number) => `10.104.${70 + (ipSeed % 100)}.${n}`;
  ipSeed++;
  const requester = bearer(await loginAs(request, users.requester, ip(1)));
  const created = await request.post(`${apiUrl}/api/requests`, { headers: requester, data: validHardwareRequest(`Matrix action ${Date.now()}-${ipSeed}`) });
  expect(created.status()).toBe(201);
  const body = (await created.json()) as { id: number; assigneeName: string; rowVersion: string };
  const otherName = assigneeNames.find((name) => name !== body.assigneeName)!;
  const admin = bearer(await loginAs(request, users.admin, ip(2)));

  const detail = (await (await request.get(`${apiUrl}/api/requests/${body.id}`, { headers: admin })).json()) as { assigneeOptions: { id: number; fullName: string }[] };
  const otherAssigneeId = detail.assigneeOptions.find((option) => option.fullName === otherName)!.id;

  return {
    id: body.id,
    rowVersion: body.rowVersion,
    otherAssigneeId,
    tokens: {
      anonymous: {},
      requester,
      otherRequester: bearer(await loginAs(request, users.otherRequester, ip(3))),
      assignee: bearer(await loginAs(request, assigneeCredentials(body.assigneeName), ip(4))),
      otherAssignee: bearer(await loginAs(request, assigneeCredentials(otherName), ip(5))),
      admin,
    },
  };
}

test.describe('Permission matrix: every action on a request, for every kind of user', () => {
  for (const row of rows) {
    for (const actor of actors) {
      test(`${row.name} as ${actor} returns ${row.expected[actor]}`, async ({ request }) => {
        const f = await fixture(request);

        expect(await row.run(request, f.tokens[actor], f)).toBe(row.expected[actor]);
      });
    }
  }
});

type Role = 'requester' | 'assignee' | 'admin';

interface RoleRow {
  method: 'GET' | 'POST' | 'PUT' | 'DELETE';
  path: string;
  allows: Role;
  /** A write with no id: only the refused roles are sent it. */
  denyOnly?: true;
}

/** An id no row has, so an allowed call to an endpoint with an id finds nothing and changes nothing. */
const NO_SUCH_ID = 999999;

/**
 * Endpoints that only one role may use. The role check runs before anything else, so any body gives the same answer.
 * The role that is allowed is only sent the endpoints that cannot change data: a read, or a write aimed at an id that
 * does not exist. A write with no id (routing, category, create) is checked for the roles that are refused, and the
 * feature tests cover what the allowed role gets.
 */
const roleRows: RoleRow[] = [
  { method: 'POST', path: '/api/requests', allows: 'requester', denyOnly: true },
  { method: 'GET', path: '/api/requests/mine', allows: 'requester' },
  { method: 'GET', path: '/api/requests/mine/summary', allows: 'requester' },
  { method: 'GET', path: '/api/requests/assigned', allows: 'assignee' },
  { method: 'GET', path: '/api/requests/assigned/summary', allows: 'assignee' },
  { method: 'GET', path: '/api/requests/all', allows: 'admin' },
  { method: 'GET', path: '/api/requests/all/summary', allows: 'admin' },
  { method: 'GET', path: '/api/admin/reports/dashboard', allows: 'admin' },
  { method: 'GET', path: '/api/admin/reports/volumes', allows: 'admin' },
  { method: 'GET', path: '/api/admin/audit', allows: 'admin' },
  { method: 'GET', path: '/api/admin/audit/export', allows: 'admin' },
  { method: 'GET', path: '/api/admin/sign-ins', allows: 'admin' },
  { method: 'GET', path: '/api/admin/sign-ins/export', allows: 'admin' },
  { method: 'GET', path: '/api/admin/users', allows: 'admin' },
  { method: 'GET', path: '/api/admin/users/options', allows: 'admin' },
  { method: 'GET', path: '/api/admin/users/summary', allows: 'admin' },
  { method: 'GET', path: `/api/admin/users/${NO_SUCH_ID}`, allows: 'admin' },
  { method: 'GET', path: `/api/admin/users/${NO_SUCH_ID}/audit`, allows: 'admin' },
  { method: 'POST', path: '/api/admin/users', allows: 'admin', denyOnly: true },
  { method: 'PUT', path: `/api/admin/users/${NO_SUCH_ID}`, allows: 'admin' },
  { method: 'POST', path: `/api/admin/users/${NO_SUCH_ID}/unlock`, allows: 'admin' },
  { method: 'POST', path: `/api/admin/users/${NO_SUCH_ID}/password`, allows: 'admin' },
  { method: 'GET', path: '/api/admin/routing', allows: 'admin' },
  { method: 'PUT', path: '/api/admin/routing', allows: 'admin', denyOnly: true },
  { method: 'GET', path: '/api/admin/catalog/category', allows: 'admin' },
  { method: 'PUT', path: '/api/admin/catalog/category', allows: 'admin', denyOnly: true },
  { method: 'GET', path: '/api/admin/catalog/sub-categories', allows: 'admin' },
  { method: 'POST', path: '/api/admin/catalog/sub-categories', allows: 'admin', denyOnly: true },
  { method: 'PUT', path: `/api/admin/catalog/sub-categories/${NO_SUCH_ID}`, allows: 'admin' },
  { method: 'DELETE', path: `/api/admin/catalog/sub-categories/${NO_SUCH_ID}`, allows: 'admin' },
  { method: 'GET', path: '/api/admin/catalog/audit', allows: 'admin' },
];

test.describe('Permission matrix: endpoints that belong to one role', () => {
  let tokens: Record<Role, Record<string, string>>;

  test.beforeAll(async ({ playwright }) => {
    const request = await playwright.request.newContext();
    tokens = {
      requester: bearer(await loginAs(request, users.requester, '10.104.69.1')),
      assignee: bearer(await loginAs(request, assigneeCredentials(assigneeNames[0]), '10.104.69.2')),
      admin: bearer(await loginAs(request, users.admin, '10.104.69.3')),
    };
    await request.dispose();
  });

  for (const row of roleRows) {
    test(`${row.method} ${row.path} is for the ${row.allows} only`, async ({ request }) => {
      const call = (headers: Record<string, string>) => request.fetch(`${apiUrl}${row.path}`, { method: row.method, headers, data: row.method === 'GET' || row.method === 'DELETE' ? undefined : {} });

      expect((await call({})).status(), 'nobody signed in').toBe(401);
      for (const role of ['requester', 'assignee', 'admin'] as const) {
        if (role === row.allows && row.denyOnly) continue;
        const status = (await call(tokens[role])).status();
        if (role === row.allows) {
          expect([401, 403], `${role} is allowed`).not.toContain(status);
        } else {
          expect(status, `${role} is not allowed`).toBe(403);
        }
      }
    });
  }
});
