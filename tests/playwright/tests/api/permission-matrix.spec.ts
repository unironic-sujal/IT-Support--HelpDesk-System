import { expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { SubCategory, validHardwareRequest } from '../support/data';
import { apiUrl, users } from '../support/env';

type Actor = 'anonymous' | 'requester' | 'otherRequester' | 'assignee' | 'admin';
type Signed = Exclude<Actor, 'anonymous'>;

const actors: Actor[] = ['anonymous', 'requester', 'otherRequester', 'assignee', 'admin'];
const clientIps: Record<Signed, string> = {
  requester: '10.20.0.1',
  otherRequester: '10.20.0.2',
  assignee: '10.20.0.3',
  admin: '10.20.0.4',
};

interface Row {
  name: string;
  method: 'GET' | 'POST';
  path: () => string;
  body?: object;
  expected: Record<Actor, number>;
}

let tokens: Record<Signed, string>;
let requestId = 0;

test.describe.configure({ mode: 'serial' });

test.beforeAll(async ({ playwright }) => {
  const request = await playwright.request.newContext();
  tokens = {
    requester: await loginAs(request, users.requester, clientIps.requester),
    otherRequester: await loginAs(request, users.otherRequester, clientIps.otherRequester),
    assignee: await loginAs(request, users.assignee, clientIps.assignee),
    admin: await loginAs(request, users.admin, clientIps.admin),
  };

  const created = await request.post(`${apiUrl}/api/requests`, {
    headers: bearer(tokens.requester),
    data: validHardwareRequest('Permission matrix request'),
  });
  requestId = ((await created.json()) as { id: number }).id;
  await request.dispose();
});

const rows: Row[] = [
  {
    name: 'list sub-categories',
    method: 'GET',
    path: () => '/api/subcategories',
    expected: { anonymous: 401, requester: 200, otherRequester: 200, assignee: 200, admin: 200 },
  },
  {
    name: 'create a request',
    method: 'POST',
    path: () => '/api/requests',
    body: { title: 'Matrix create', description: 'Created by the permission matrix.', subCategoryId: SubCategory.Outage },
    expected: { anonymous: 401, requester: 201, otherRequester: 201, assignee: 403, admin: 403 },
  },
  {
    name: 'list my requests',
    method: 'GET',
    path: () => '/api/requests/mine',
    expected: { anonymous: 401, requester: 200, otherRequester: 200, assignee: 403, admin: 403 },
  },
  {
    name: 'read a request',
    method: 'GET',
    path: () => `/api/requests/${requestId}`,
    expected: { anonymous: 401, requester: 200, otherRequester: 404, assignee: 404, admin: 200 },
  },
  {
    name: 'read a request history',
    method: 'GET',
    path: () => `/api/requests/${requestId}/history`,
    expected: { anonymous: 401, requester: 200, otherRequester: 404, assignee: 404, admin: 200 },
  },
  {
    name: 'read who I am',
    method: 'GET',
    path: () => '/api/auth/me',
    expected: { anonymous: 401, requester: 200, otherRequester: 200, assignee: 200, admin: 200 },
  },
];

for (const row of rows) {
  for (const actor of actors) {
    test(`${row.name} as ${actor} returns ${row.expected[actor]}`, async ({ request }) => {
      const headers = actor === 'anonymous' ? {} : bearer(tokens[actor]);

      const response = await request.fetch(`${apiUrl}${row.path()}`, {
        method: row.method,
        headers,
        data: row.body,
      });

      expect(response.status()).toBe(row.expected[actor]);
    });
  }
}