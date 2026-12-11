import { APIRequestContext, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { SubCategory, validHardwareRequest } from '../support/data';
import { apiUrl, users } from '../support/env';

let headers: Record<string, string>;

test.beforeAll(async ({ playwright }) => {
  const request = await playwright.request.newContext();
  headers = bearer(await loginAs(request, users.requester, '10.30.0.1'));
  await request.dispose();
});

function create(request: APIRequestContext, body: object) {
  return request.post(`${apiUrl}/api/requests`, { headers, data: body });
}

test.describe('raising requests', () => {
  test('Hardware, Network and Outage get their default priority and start as New', async ({ request }) => {
    const cases = [
      { body: validHardwareRequest('Hardware check'), priority: 'Medium' },
      {
        body: { title: 'Network check', description: 'The Wi-Fi drops in the meeting room.', subCategoryId: SubCategory.Network },
        priority: 'Medium',
      },
      {
        body: { title: 'Outage check', description: 'Nobody in the office can send mail.', subCategoryId: SubCategory.Outage },
        priority: 'High',
      },
    ];

    for (const item of cases) {
      const response = await create(request, item.body);
      expect(response.status()).toBe(201);

      const created = await response.json();
      expect(created.priority).toBe(item.priority);
      expect(created.status).toBe('New');
      expect(created.reference).toMatch(/^IT-[0-9]{6}$/);
    }
  });

  test('ignores a priority, status, assignee or requester sent by the client', async ({ request }) => {
    const response = await create(request, {
      ...validHardwareRequest('Extra fields check'),
      priority: 'Critical',
      status: 'Resolved',
      assigneeId: 1,
      requesterId: 1,
    });

    expect(response.status()).toBe(201);
    const created = await response.json();
    expect(created.priority).toBe('Medium');
    expect(created.status).toBe('New');
    expect(created.assigneeName).not.toBe('Asha Admin');
    expect(created.requesterName).toBe('Ravi Requester');
  });

  test('records the creation and the automatic assignment in the history', async ({ request }) => {
    const created = await (await create(request, validHardwareRequest('History check'))).json();

    const history = await request.get(`${apiUrl}/api/requests/${created.id}/history`, { headers });

    expect(history.status()).toBe(200);
    const entries = await history.json();
    expect(entries[0]).toMatchObject({ eventType: 'Created', newValue: 'New', actorName: 'Ravi Requester' });
    expect(entries.map((entry: { eventType: string }) => entry.eventType)).toEqual(['Created', 'Assigned']);
  });

  test('keeps markup typed into a request as plain text', async ({ request }) => {
    const title = '<script>alert(1)</script> check';

    const created = await (await create(request, validHardwareRequest(title))).json();

    expect(created.title).toBe(title);
  });

  test('lists my requests, newest first, and refuses an invalid page size', async ({ request }) => {
    const list = await request.get(`${apiUrl}/api/requests/mine?page=1&pageSize=10`, { headers });
    expect(list.status()).toBe(200);
    const page = await list.json();
    expect(page.totalCount).toBeGreaterThan(0);

    const times = page.items.map((item: { createdAt: string }) => new Date(item.createdAt).getTime());
    expect(times).toEqual([...times].sort((a: number, b: number) => b - a));

    const invalid = await request.get(`${apiUrl}/api/requests/mine?page=1&pageSize=7`, { headers });
    expect(invalid.status()).toBe(400);
    expect((await invalid.json()).errors.pageSize).toBeTruthy();
  });
});

test.describe('refusing bad input', () => {
  test('Hardware needs an asset tag and a device type', async ({ request }) => {
    const response = await create(request, {
      title: 'Missing fields',
      description: 'The asset tag and device type are missing.',
      subCategoryId: SubCategory.Hardware,
    });

    expect(response.status()).toBe(400);
    const errors = (await response.json()).errors;
    expect(errors.assetTag).toBeTruthy();
    expect(errors.deviceType).toBeTruthy();
  });

  test('rejects a badly formatted asset tag', async ({ request }) => {
    const response = await create(request, { ...validHardwareRequest('Bad tag check'), assetTag: 'bad tag!' });

    expect(response.status()).toBe(400);
    expect((await response.json()).errors.assetTag).toBeTruthy();
  });

  test('Account & Access needs a system or application', async ({ request }) => {
    const body = {
      title: 'Access request',
      description: 'I need access to the shared finance folder.',
      subCategoryId: SubCategory.AccountAccess,
    };

    const missing = await create(request, body);
    expect(missing.status()).toBe(400);
    expect((await missing.json()).errors.targetSystem).toBeTruthy();

    const given = await create(request, { ...body, targetSystem: 'Shared finance folder' });
    expect(given.status()).toBe(201);
  });

  test('refuses VPN Access for now', async ({ request }) => {
    const response = await create(request, {
      title: 'VPN please',
      description: 'I need VPN access for the project.',
      subCategoryId: SubCategory.Vpn,
    });

    expect(response.status()).toBe(400);
    expect((await response.json()).errors.subCategoryId).toBeTruthy();
  });

  test('refuses a short title and a short description', async ({ request }) => {
    const response = await create(request, { title: 'abc', description: 'short', subCategoryId: SubCategory.Outage });

    expect(response.status()).toBe(400);
    const errors = (await response.json()).errors;
    expect(errors.title).toBeTruthy();
    expect(errors.description).toBeTruthy();
  });
});