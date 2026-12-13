import { APIRequestContext, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, assigneeCredentials, assigneeNames, users } from '../support/env';

interface AuditLine {
  id: number;
  action: string;
  area: string;
  actorName: string | null;
  targetName: string | null;
  subject: string | null;
  detail: string | null;
  createdAt: string;
}

interface AuditPage {
  items: AuditLine[];
  page: number;
  pageSize: number;
  totalCount: number;
}

const run = Date.now().toString(36);
const strong = 'Temp_Pass_9#';
const base = `${apiUrl}/api/admin/audit`;
let counter = 0;
let admin: Record<string, string>;

async function makePerson(request: APIRequestContext, fullName: string) {
  const response = await request.post(`${apiUrl}/api/admin/users`, {
    headers: admin,
    data: { fullName, email: `audit.${run}.${++counter}@helpdesk.local`, role: 'Requester', department: 'Testing', reportingManagerId: null, password: strong, isActive: true },
  });
  expect(response.status(), await response.text()).toBe(201);
  return (await response.json()) as { id: number; fullName: string };
}

async function lines(request: APIRequestContext, query: Record<string, string | number> = {}): Promise<AuditPage> {
  const response = await request.get(base, { headers: admin, params: query });
  expect(response.status(), await response.text()).toBe(200);
  return (await response.json()) as AuditPage;
}

const today = () => new Date().toISOString().slice(0, 10);
const daysFromToday = (days: number) => new Date(Date.now() + days * 86_400_000).toISOString().slice(0, 10);

test.beforeAll(async ({ playwright }) => {
  const request = await playwright.request.newContext();
  admin = bearer(await loginAs(request, users.admin, '10.105.10.1'));
  await request.dispose();
});

test.describe('The audit log', () => {
  test('shows an account change with who did it and to whom, and never a password', async ({ request }) => {
    const person = await makePerson(request, `Audit Person ${run}`);
    await request.post(`${apiUrl}/api/admin/users/${person.id}/password`, { headers: admin, data: { newPassword: 'Another_Pass_7!' } });

    const page = await lines(request, { search: `Audit Person ${run}` });

    expect(page.items.map((item) => item.action).sort()).toEqual(['PasswordSet', 'UserCreated']);
    const created = page.items.find((item) => item.action === 'UserCreated')!;
    expect(created).toMatchObject({ area: 'Users', actorName: 'Asha Admin', targetName: `Audit Person ${run}`, subject: null });
    expect(created.detail).toBe('Created as Requester.');
    expect(new Date(created.createdAt).getTime()).toBeGreaterThan(Date.now() - 60_000);
    expect(JSON.stringify(page)).not.toContain(strong);
    expect(JSON.stringify(page)).not.toContain('Another_Pass_7!');
  });

  test('shows a catalogue change under the catalogue area', async ({ request }) => {
    const name = `Audit Catalogue ${run}`;
    const created = await request.post(`${apiUrl}/api/admin/catalog/sub-categories`, {
      headers: admin,
      data: {
        name, description: 'Made by the audit tests.', defaultPriority: 'Medium', minimumPriority: 'Low', requiresApproval: false,
        assetTagRule: 'Hidden', deviceTypeRule: 'Hidden', requiresTargetSystem: false, requiresVpnDetails: false, isOutage: false, isActive: false,
      },
    });
    expect(created.status(), await created.text()).toBe(201);

    const catalogue = await lines(request, { area: 'catalog', search: name });
    expect(catalogue.items).toHaveLength(1);
    expect(catalogue.items[0]).toMatchObject({ action: 'SubCategoryCreated', area: 'Catalog', actorName: 'Asha Admin', subject: 'SubCategory', targetName: null });

    expect((await lines(request, { area: 'users', search: name })).totalCount).toBe(0);
  });

  test('filters by action and by day, with both end days included in full', async ({ request }) => {
    const person = await makePerson(request, `Audit Filter ${run}`);

    expect((await lines(request, { action: 'UserCreated', search: person.fullName })).totalCount).toBe(1);
    expect((await lines(request, { action: 'PasswordSet', search: person.fullName })).totalCount).toBe(0);
    expect((await lines(request, { from: daysFromToday(-1), to: daysFromToday(1), search: person.fullName })).totalCount).toBe(1);
    expect((await lines(request, { from: daysFromToday(2), search: person.fullName })).totalCount).toBe(0);
    expect((await lines(request, { to: daysFromToday(-2), search: person.fullName })).totalCount).toBe(0);
    // Today is in range whichever hour of the UTC day it is.
    expect((await lines(request, { from: today(), to: today(), search: person.fullName })).totalCount).toBe(1);
  });

  test('puts the newest line first and pages with the same total', async ({ request }) => {
    await makePerson(request, `Audit Order ${run} one`);
    await makePerson(request, `Audit Order ${run} two`);

    const first = await lines(request, { search: `Audit Order ${run}`, pageSize: 10 });
    expect(first.items.map((item) => item.targetName)).toEqual([`Audit Order ${run} two`, `Audit Order ${run} one`]);

    const second = await lines(request, { search: `Audit Order ${run}`, pageSize: 10, page: 2 });
    expect(second.items).toHaveLength(0);
    expect(second.totalCount).toBe(2);
  });

  test('refuses a bad filter with field errors', async ({ request }) => {
    for (const [query, field] of [
      [{ area: 'requests' }, 'area'],
      [{ action: 'DropTable' }, 'action'],
      [{ pageSize: 7 }, 'pageSize'],
      [{ page: 0 }, 'page'],
      [{ from: '2026-12-05', to: '2026-12-01' }, 'to'],
      [{ search: 'x'.repeat(101) }, 'search'],
    ] as const) {
      const response = await request.get(base, { headers: admin, params: query });
      expect(response.status(), JSON.stringify(query)).toBe(400);
      expect(Object.keys(((await response.json()) as { errors: Record<string, string[]> }).errors), JSON.stringify(query)).toContain(field);
    }
  });

  test('exports the matching lines as a CSV file and defuses text that looks like a formula', async ({ request }) => {
    const person = await makePerson(request, `=SUM(1,1) Audit ${run}`);

    const response = await request.get(`${base}/export`, { headers: admin, params: { search: `Audit ${run}`, action: 'UserCreated' } });

    expect(response.status()).toBe(200);
    expect(response.headers()['content-type']).toContain('text/csv');
    expect(response.headers()['content-disposition']).toMatch(/attachment; filename=audit-log-\d{8}-\d{4}\.csv/);
    expect(response.headers()['x-export-rows']).toBe('1');
    expect(response.headers()['x-export-truncated']).toBe('false');
    const body = (await response.body()).toString('utf8');
    expect(body.charCodeAt(0)).toBe(0xfeff);
    const [header, row] = body.slice(1).split('\r\n');
    expect(header).toBe('When (UTC),Area,Action,Done by,Done to,Subject,Detail');
    expect(row).toContain('"Users","UserCreated","Asha Admin"');
    expect(row).toContain(`"'=SUM(1,1) Audit ${run}"`);
    expect(person.fullName).toContain('=SUM');
  });

  test('exports nothing but the header when nothing matches', async ({ request }) => {
    const response = await request.get(`${base}/export`, { headers: admin, params: { search: `no-such-line-${run}` } });

    expect(response.status()).toBe(200);
    expect(response.headers()['x-export-rows']).toBe('0');
    expect((await response.body()).toString('utf8').slice(1)).toBe('When (UTC),Area,Action,Done by,Done to,Subject,Detail\r\n');
  });

  test('is for Admins only, and not cached', async ({ request }) => {
    const requester = bearer(await loginAs(request, users.requester, '10.105.10.2'));
    const assignee = bearer(await loginAs(request, assigneeCredentials(assigneeNames[0]), '10.105.10.3'));

    for (const path of [base, `${base}/export`]) {
      expect((await request.get(path)).status(), `${path} signed out`).toBe(401);
      expect((await request.get(path, { headers: requester })).status(), `${path} Requester`).toBe(403);
      expect((await request.get(path, { headers: assignee })).status(), `${path} Assignee`).toBe(403);
    }

    const ok = await request.get(base, { headers: admin });
    expect(ok.headers()['cache-control']).toContain('no-store');
  });
});
