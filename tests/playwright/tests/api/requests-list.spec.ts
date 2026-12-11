import { expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { SubCategory, validHardwareRequest } from '../support/data';
import { apiUrl, users } from '../support/env';

let headers: Record<string, string>;
let assigneeHeaders: Record<string, string>;
const tag = `listcheck${Date.now()}`;

test.beforeAll(async ({ playwright }) => {
  const request = await playwright.request.newContext();
  headers = bearer(await loginAs(request, users.otherRequester, '10.50.0.1'));
  assigneeHeaders = bearer(await loginAs(request, users.assignee, '10.50.0.2'));

  const bodies = [
    { ...validHardwareRequest(`${tag} laptop`) },
    { title: `${tag} outage`, description: 'Nobody in the office can send mail.', subCategoryId: SubCategory.Outage },
    { title: `${tag} wifi`, description: 'The Wi-Fi drops in the meeting room.', subCategoryId: SubCategory.Network },
  ];
  for (const body of bodies) {
    const response = await request.post(`${apiUrl}/api/requests`, { headers, data: body });
    expect(response.status()).toBe(201);
  }
  await request.dispose();
});

test.describe('filtering and sorting my requests', () => {
  test('searches the title and combines the search with a priority filter', async ({ request }) => {
    const search = await request.get(`${apiUrl}/api/requests/mine?search=${tag}`, { headers });
    expect((await search.json()).totalCount).toBe(3);

    const high = await request.get(`${apiUrl}/api/requests/mine?search=${tag}&priority=High`, { headers });
    const page = await high.json();
    expect(page.totalCount).toBe(1);
    expect(page.items[0].title).toContain('outage');
  });

  test('filters by sub-category and by status', async ({ request }) => {
    const byCategory = await request.get(
      `${apiUrl}/api/requests/mine?search=${tag}&subCategoryId=${SubCategory.Network}`,
      { headers },
    );
    expect((await byCategory.json()).totalCount).toBe(1);

    const resolved = await request.get(`${apiUrl}/api/requests/mine?search=${tag}&status=Resolved`, { headers });
    expect((await resolved.json()).totalCount).toBe(0);
  });

  test('sorts by priority, most urgent first when ascending', async ({ request }) => {
    const urgentFirst = await request.get(`${apiUrl}/api/requests/mine?search=${tag}&sort=Priority&descending=false`, { headers });
    expect((await urgentFirst.json()).items[0].priority).toBe('High');

    const urgentLast = await request.get(`${apiUrl}/api/requests/mine?search=${tag}&sort=Priority&descending=true`, { headers });
    expect((await urgentLast.json()).items[0].priority).toBe('Medium');
  });

  test('treats a percent sign in the search as text, not as a wildcard', async ({ request }) => {
    const response = await request.get(`${apiUrl}/api/requests/mine?search=${encodeURIComponent('%')}`, { headers });

    expect(response.status()).toBe(200);
    expect((await response.json()).totalCount).toBe(0);
  });

  test('refuses an unknown status, a reversed date range and a malformed query value', async ({ request }) => {
    const status = await request.get(`${apiUrl}/api/requests/mine?status=Nope`, { headers });
    expect(status.status()).toBe(400);

    const range = await request.get(`${apiUrl}/api/requests/mine?createdFrom=2026-12-10&createdTo=2026-12-01`, { headers });
    expect(range.status()).toBe(400);
    expect((await range.json()).errors.createdTo).toBeTruthy();

    const malformed = await request.get(`${apiUrl}/api/requests/mine?page=abc`, { headers });
    expect(malformed.status()).toBe(400);
    expect((await malformed.json()).traceId).toBeTruthy();
  });
});

test.describe('the summary and the catalog', () => {
  test('counts my active requests and keeps the summary to Requesters', async ({ request }) => {
    const summary = await request.get(`${apiUrl}/api/requests/mine/summary`, { headers });
    expect(summary.status()).toBe(200);
    const counts = await summary.json();
    expect(counts.active).toBeGreaterThanOrEqual(3);
    expect(counts.resolvedLast30Days).toBe(0);

    const forbidden = await request.get(`${apiUrl}/api/requests/mine/summary`, { headers: assigneeHeaders });
    expect(forbidden.status()).toBe(403);
  });

  test('every sub-category carries its minimum priority and SLA target', async ({ request }) => {
    const response = await request.get(`${apiUrl}/api/subcategories`, { headers });
    expect(response.status()).toBe(200);

    const items = (await response.json()) as { name: string; defaultPriority: string; minimumPriority: string; slaTargetMinutes: number }[];
    expect(items).toHaveLength(9);
    const outage = items.find((item) => item.name === 'Server / Network Outage');
    expect(outage?.defaultPriority).toBe('High');
    expect(outage?.slaTargetMinutes).toBe(480);
    expect(items.every((item) => item.minimumPriority && item.slaTargetMinutes > 0)).toBe(true);
  });

  test('the profile includes the department', async ({ request }) => {
    const me = await request.get(`${apiUrl}/api/auth/me`, { headers });

    expect(me.status()).toBe(200);
    expect((await me.json()).department).toBe('Engineering');
  });
});
