import { expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { SubCategory, validHardwareRequest } from '../support/data';
import { apiUrl, assigneeCredentials, assigneeNames, users } from '../support/env';

/** assignee is the Assignee the request was auto-assigned to; otherAssignee is any other Assignee. */
type Actor = 'anonymous' | 'requester' | 'otherRequester' | 'assignee' | 'otherAssignee' | 'admin';
type Signed = Exclude<Actor, 'anonymous'>;

const actors: Actor[] = ['anonymous', 'requester', 'otherRequester', 'assignee', 'otherAssignee', 'admin'];
const clientIps: Record<Signed, string> = {
  requester: '10.20.0.1',
  otherRequester: '10.20.0.2',
  assignee: '10.20.0.3',
  otherAssignee: '10.20.0.5',
  admin: '10.20.0.4',
};

interface Row {
  name: string;
  method: 'GET' | 'POST';
  path: () => string;
  body?: object;
  headers?: Record<string, string>;
  expected: Record<Actor, number>;
}

let tokens: Record<Signed, string>;
let requestId = 0;

test.describe.configure({ mode: 'serial' });

test.beforeAll(async ({ playwright }) => {
  const request = await playwright.request.newContext();
  const requester = await loginAs(request, users.requester, clientIps.requester);
  const created = await request.post(`${apiUrl}/api/requests`, {
    headers: bearer(requester),
    data: validHardwareRequest('Permission matrix request'),
  });
  const body = (await created.json()) as { id: number; assigneeName: string };
  requestId = body.id;
  expect(body.assigneeName, 'the request should be assigned automatically').toBeTruthy();

  // The catch-up needs something written on the request.
  const written = await request.post(`${apiUrl}/api/requests/${requestId}/comments`, {
    headers: bearer(requester),
    data: { body: 'It still does not start after the restart.', isInternal: false },
  });
  expect(written.status()).toBe(201);

  const other = assigneeNames.find((name) => name !== body.assigneeName)!;
  tokens = {
    requester,
    otherRequester: await loginAs(request, users.otherRequester, clientIps.otherRequester),
    assignee: await loginAs(request, assigneeCredentials(body.assigneeName), clientIps.assignee),
    otherAssignee: await loginAs(request, assigneeCredentials(other), clientIps.otherAssignee),
    admin: await loginAs(request, users.admin, clientIps.admin),
  };
  await request.dispose();
});

const rows: Row[] = [
  {
    name: 'list sub-categories',
    method: 'GET',
    path: () => '/api/subcategories',
    expected: { anonymous: 401, requester: 200, otherRequester: 200, assignee: 200, otherAssignee: 200, admin: 200 },
  },
  {
    name: 'create a request',
    method: 'POST',
    path: () => '/api/requests',
    body: { title: 'Matrix create', description: 'Created by the permission matrix.', subCategoryId: SubCategory.Outage },
    expected: { anonymous: 401, requester: 201, otherRequester: 201, assignee: 403, otherAssignee: 403, admin: 403 },
  },
  {
    name: 'list my requests',
    method: 'GET',
    path: () => '/api/requests/mine',
    expected: { anonymous: 401, requester: 200, otherRequester: 200, assignee: 403, otherAssignee: 403, admin: 403 },
  },
  {
    name: 'read a request',
    method: 'GET',
    path: () => `/api/requests/${requestId}`,
    expected: { anonymous: 401, requester: 200, otherRequester: 404, assignee: 200, otherAssignee: 404, admin: 200 },
  },
  {
    name: 'read a request history',
    method: 'GET',
    path: () => `/api/requests/${requestId}/history`,
    expected: { anonymous: 401, requester: 200, otherRequester: 404, assignee: 200, otherAssignee: 404, admin: 200 },
  },
  {
    name: 'read comments',
    method: 'GET',
    path: () => `/api/requests/${requestId}/comments`,
    expected: { anonymous: 401, requester: 200, otherRequester: 404, assignee: 200, otherAssignee: 404, admin: 200 },
  },
  {
    name: 'ask for assignee suggestions',
    method: 'GET',
    path: () => `/api/requests/${requestId}/assignee-suggestions`,
    headers: { 'X-Forwarded-For': '10.106.51.250' },
    expected: { anonymous: 401, requester: 403, otherRequester: 404, assignee: 403, otherAssignee: 404, admin: 200 },
  },
  {
    name: 'ask for a priority suggestion',
    method: 'GET',
    path: () => `/api/requests/${requestId}/priority-suggestion`,
    headers: { 'X-Forwarded-For': '10.106.72.250' },
    expected: { anonymous: 401, requester: 403, otherRequester: 404, assignee: 200, otherAssignee: 404, admin: 200 },
  },
  {
    name: 'ask for a catch-up',
    method: 'GET',
    path: () => `/api/requests/${requestId}/catch-up`,
    headers: { 'X-Forwarded-For': '10.106.85.250' },
    expected: { anonymous: 401, requester: 403, otherRequester: 404, assignee: 200, otherAssignee: 404, admin: 200 },
  },
  {
    name: 'ask for a reply draft',
    method: 'POST',
    path: () => `/api/requests/${requestId}/reply-draft`,
    body: {},
    headers: { 'X-Forwarded-For': '10.106.85.251' },
    expected: { anonymous: 401, requester: 403, otherRequester: 404, assignee: 200, otherAssignee: 404, admin: 200 },
  },
  {
    name: 'ask for the digest',
    method: 'GET',
    path: () => '/api/admin/reports/digest?days=7',
    headers: { 'X-Forwarded-For': '10.106.129.250' },
    expected: { anonymous: 401, requester: 403, otherRequester: 403, assignee: 403, otherAssignee: 403, admin: 200 },
  },
  {
    name: 'read which AI features are on',
    method: 'GET',
    path: () => '/api/ai/features',
    expected: { anonymous: 401, requester: 200, otherRequester: 200, assignee: 200, otherAssignee: 200, admin: 200 },
  },
  {
    name: 'chat with the intake assistant',
    method: 'POST',
    path: () => '/api/ai/intake',
    body: { messages: [{ role: 'user', text: 'My laptop will not boot after the update.' }] },
    headers: { 'X-Forwarded-For': '10.106.40.250' },
    expected: { anonymous: 401, requester: 200, otherRequester: 200, assignee: 403, otherAssignee: 403, admin: 403 },
  },
  {
    name: 'ask the assignee assistant',
    method: 'POST',
    path: () => '/api/ai/assistant',
    body: { messages: [{ fromUser: true, text: 'What needs my first attention?' }], utcOffsetMinutes: 0 },
    headers: { 'X-Forwarded-For': '10.106.41.250' },
    expected: { anonymous: 401, requester: 403, otherRequester: 403, assignee: 200, otherAssignee: 200, admin: 403 },
  },
  {
    name: 'ask the requester assistant',
    method: 'POST',
    path: () => '/api/ai/requester-assistant',
    body: { messages: [{ fromUser: true, text: 'Do I need to do anything?' }], utcOffsetMinutes: 0 },
    headers: { 'X-Forwarded-For': '10.106.42.250' },
    expected: { anonymous: 401, requester: 200, otherRequester: 200, assignee: 403, otherAssignee: 403, admin: 403 },
  },
  {
    name: 'ask the admin assistant',
    method: 'POST',
    path: () => '/api/ai/admin-assistant',
    body: { messages: [{ fromUser: true, text: 'What needs my attention?' }], utcOffsetMinutes: 0 },
    headers: { 'X-Forwarded-For': '10.108.20.250' },
    expected: { anonymous: 401, requester: 403, otherRequester: 403, assignee: 403, otherAssignee: 403, admin: 200 },
  },
  {
    name: 'read what needs the admin attention',
    method: 'GET',
    path: () => '/api/ai/admin-assistant/attention?utcOffsetMinutes=0',
    expected: { anonymous: 401, requester: 403, otherRequester: 403, assignee: 403, otherAssignee: 403, admin: 200 },
  },
  {
    name: 'read who I am',
    method: 'GET',
    path: () => '/api/auth/me',
    expected: { anonymous: 401, requester: 200, otherRequester: 200, assignee: 200, otherAssignee: 200, admin: 200 },
  },
  {
    // Nothing is filled in, so this changes nothing and counts as no wrong attempt; it only shows who may reach the endpoint.
    name: 'choose a password with nothing filled in',
    method: 'POST',
    path: () => '/api/auth/change-password',
    body: { currentPassword: '', newPassword: '' },
    headers: { 'X-Forwarded-For': '10.109.20.250' },
    expected: { anonymous: 401, requester: 400, otherRequester: 400, assignee: 400, otherAssignee: 400, admin: 400 },
  },
];

for (const row of rows) {
  for (const actor of actors) {
    test(`${row.name} as ${actor} returns ${row.expected[actor]}`, async ({ request }) => {
      const headers = { ...(actor === 'anonymous' ? {} : bearer(tokens[actor])), ...row.headers };

      const response = await request.fetch(`${apiUrl}${row.path()}`, {
        method: row.method,
        headers,
        data: row.body,
      });

      expect(response.status()).toBe(row.expected[actor]);
    });
  }
}
