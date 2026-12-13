import { APIRequestContext, APIResponse, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { SubCategory } from '../support/data';
import { apiUrl, users } from '../support/env';

interface SubView {
  id: number;
  name: string;
  description: string;
  defaultPriority: string;
  minimumPriority: string;
  slaTargetMinutes: number;
  requiresApproval: boolean;
  assetTagRule: string;
  deviceTypeRule: string;
  requiresTargetSystem: boolean;
  requiresVpnDetails: boolean;
  isOutage: boolean;
  isActive: boolean;
  requestCount: number;
  openRequestCount: number;
}

interface CategoryView {
  id: number;
  name: string;
  description: string;
  isActive: boolean;
  subCategoryCount: number;
  activeSubCategoryCount: number;
}

const run = Date.now().toString(36);
let counter = 0;
let admin: Record<string, string>;
let requester: Record<string, string>;

const base = `${apiUrl}/api/admin/catalog`;

const form = (overrides: Record<string, unknown> = {}) => ({
  name: `Pw Catalogue ${run} ${++counter}`,
  description: 'Created by the catalogue tests.',
  defaultPriority: 'Medium',
  minimumPriority: 'Low',
  requiresApproval: false,
  assetTagRule: 'Hidden',
  deviceTypeRule: 'Hidden',
  requiresTargetSystem: false,
  requiresVpnDetails: false,
  isOutage: false,
  isActive: true,
  ...overrides,
});

async function create(request: APIRequestContext, overrides: Record<string, unknown> = {}): Promise<SubView> {
  const response = await request.post(`${base}/sub-categories`, { headers: admin, data: form(overrides) });
  expect(response.status(), await response.text()).toBe(201);
  return (await response.json()) as SubView;
}

const edit = (request: APIRequestContext, item: SubView, overrides: Record<string, unknown> = {}) =>
  request.put(`${base}/sub-categories/${item.id}`, { headers: admin, data: { ...form(), ...asForm(item), ...overrides } });

function asForm(item: SubView): Record<string, unknown> {
  const { id: _id, slaTargetMinutes: _sla, requestCount: _count, openRequestCount: _open, ...rest } = item;
  return rest;
}

async function listAll(request: APIRequestContext): Promise<SubView[]> {
  const response = await request.get(`${base}/sub-categories`, { headers: admin });
  expect(response.status()).toBe(200);
  return (await response.json()) as SubView[];
}

async function publicNames(request: APIRequestContext): Promise<string[]> {
  const response = await request.get(`${apiUrl}/api/subcategories`, { headers: requester });
  return ((await response.json()) as { name: string }[]).map((item) => item.name);
}

async function fieldErrors(response: APIResponse): Promise<Record<string, string[]>> {
  return ((await response.json()).errors ?? {}) as Record<string, string[]>;
}

const raise = (request: APIRequestContext, subCategoryId: number, title = 'Catalogue check request') =>
  request.post(`${apiUrl}/api/requests`, { headers: requester, data: { title, description: 'Raised by the catalogue tests.', subCategoryId } });

test.beforeAll(async ({ playwright }) => {
  const request = await playwright.request.newContext();
  admin = bearer(await loginAs(request, users.admin, '10.103.0.1'));
  requester = bearer(await loginAs(request, users.requester, '10.103.0.2'));
  await request.dispose();
});

test.afterAll(async ({ playwright }) => {
  const request = await playwright.request.newContext();
  for (const item of (await listAll(request)).filter((entry) => entry.name.includes(run))) {
    await request.delete(`${base}/sub-categories/${item.id}`, { headers: admin });
  }

  await request.dispose();
});

test.describe('Admin catalogue management', () => {
  test('only an Admin may use any catalogue-management endpoint', async ({ request }) => {
    const assignee = bearer(await loginAs(request, users.assignee, '10.103.1.1'));
    const calls: [string, string, object?][] = [
      ['GET', `${base}/category`],
      ['PUT', `${base}/category`, { name: 'X', description: 'Y', isActive: true }],
      ['GET', `${base}/sub-categories`],
      ['POST', `${base}/sub-categories`, form()],
      ['PUT', `${base}/sub-categories/1`, form()],
      ['DELETE', `${base}/sub-categories/1`],
      ['GET', `${base}/audit`],
    ];

    for (const [method, url, data] of calls) {
      expect((await request.fetch(url, { method, data })).status(), `${method} ${url} anonymous`).toBe(401);
      for (const headers of [requester, assignee]) {
        expect((await request.fetch(url, { method, headers, data })).status(), `${method} ${url} as non-admin`).toBe(403);
      }
    }
  });

  test('lists the nine seeded sub-categories with request counts, and the Outage is locked to High', async ({ request }) => {
    const items = await listAll(request);

    expect(items.length).toBeGreaterThanOrEqual(9);
    expect(items.slice(0, 9).map((item) => item.name)).toEqual([
      'Hardware',
      'Software Installation',
      'Network / Wi-Fi',
      'Server / Network Outage',
      'Account & Access',
      'Password Reset & Account Unlock',
      'VPN Access',
      'Email & Collaboration',
      'Printer & Peripherals',
    ]);
    const outage = items.find((item) => item.id === SubCategory.Outage)!;
    expect(outage).toMatchObject({ defaultPriority: 'High', minimumPriority: 'High', isOutage: true, isActive: true, slaTargetMinutes: 480 });
    expect(items.find((item) => item.id === SubCategory.Vpn)).toMatchObject({ requiresApproval: true, requiresVpnDetails: true });
    expect(items.find((item) => item.id === SubCategory.Hardware)).toMatchObject({ assetTagRule: 'Required', deviceTypeRule: 'Required' });
  });

  test('creates a sub-category that Requesters can then pick, and writes it to the change log', async ({ request }) => {
    const item = await create(request, { name: `Pw Licences ${run}`, defaultPriority: 'High', requiresApproval: true, assetTagRule: 'Optional' });

    expect(item).toMatchObject({ isActive: true, defaultPriority: 'High', minimumPriority: 'Low', requiresApproval: true, assetTagRule: 'Optional', requestCount: 0, slaTargetMinutes: 480 });
    expect(await publicNames(request)).toContain(`Pw Licences ${run}`);

    const audit = (await (await request.get(`${base}/audit`, { headers: admin })).json()) as { action: string; actorName: string; detail: string }[];
    expect(audit[0]).toMatchObject({ action: 'SubCategoryCreated', actorName: 'Asha Admin' });
    expect(audit[0].detail).toContain(`Pw Licences ${run}`);
  });

  test('a duplicate name is 409 on the name field, whatever the letter case or spacing', async ({ request }) => {
    const item = await create(request);

    for (const name of [item.name.toUpperCase(), `  ${item.name.toLowerCase()}  `, 'hardware']) {
      const response = await request.post(`${base}/sub-categories`, { headers: admin, data: form({ name }) });
      expect(response.status(), name).toBe(409);
      expect((await fieldErrors(response)).name).toEqual(['Another sub-category already has this name.']);
    }

    const clash = await edit(request, item, { name: 'Hardware' });
    expect(clash.status()).toBe(409);
    expect((await edit(request, item)).status()).toBe(200);
  });

  test('refuses bad input with field errors: blank text, too long, Critical, a default below the minimum, a bad outage', async ({ request }) => {
    const send = (overrides: Record<string, unknown>) => request.post(`${base}/sub-categories`, { headers: admin, data: form(overrides) });

    expect((await fieldErrors(await send({ name: ' ' }))).name).toEqual(['Name is required.']);
    expect((await fieldErrors(await send({ name: 'x'.repeat(101) }))).name).toBeTruthy();
    expect((await fieldErrors(await send({ description: '' }))).description).toEqual(['Description is required.']);
    expect((await fieldErrors(await send({ description: 'x'.repeat(501) }))).description).toBeTruthy();
    expect((await fieldErrors(await send({ defaultPriority: 'Critical', minimumPriority: 'Critical' }))).defaultPriority).toEqual([
      'Critical is never a default priority. Choose High, Medium or Low.',
    ]);
    expect((await fieldErrors(await send({ minimumPriority: 'Critical' }))).minimumPriority?.[0]).toContain('cannot be Critical');
    expect((await send({ assetTagRule: 'Sometimes' })).status()).toBe(400);

    const lower = await send({ defaultPriority: 'Low', minimumPriority: 'High' });
    expect(lower.status()).toBe(400);
    expect((await fieldErrors(lower)).defaultPriority).toEqual([
      'The default priority (Low) is lower than the minimum priority (High). Raise the default or lower the minimum.',
    ]);

    const outage = await send({ isOutage: true, defaultPriority: 'Medium', minimumPriority: 'Low' });
    expect((await fieldErrors(outage)).minimumPriority).toEqual(['An outage sub-category has a minimum priority of High.']);
    expect((await fieldErrors(outage)).defaultPriority).toEqual(['An outage sub-category has a default priority of High.']);
    expect((await send({ defaultPriority: 'Urgent' })).status()).toBe(400);
  });

  test('a changed default priority reaches new requests only', async ({ request }) => {
    const item = await create(request, { defaultPriority: 'Medium' });
    const before = await raise(request, item.id, 'Raised before the change');
    expect(before.status()).toBe(201);
    const beforeBody = (await before.json()) as { id: number; priority: string; slaTargetMinutes: number };
    expect(beforeBody).toMatchObject({ priority: 'Medium', slaTargetMinutes: 1440 });

    const saved = await edit(request, item, { defaultPriority: 'High' });
    expect(saved.status()).toBe(200);
    expect(await saved.json()).toMatchObject({ defaultPriority: 'High', slaTargetMinutes: 480, requestCount: 1 });

    const after = (await (await raise(request, item.id, 'Raised after the change')).json()) as { priority: string; slaTargetMinutes: number };
    expect(after).toMatchObject({ priority: 'High', slaTargetMinutes: 480 });

    const existing = (await (await request.get(`${apiUrl}/api/requests/${beforeBody.id}`, { headers: requester })).json()) as { priority: string; slaTargetMinutes: number };
    expect(existing).toMatchObject({ priority: 'Medium', slaTargetMinutes: 1440 });
  });

  test('a deactivated sub-category cannot be picked, stays on its requests, and can be activated again', async ({ request }) => {
    const item = await create(request);
    const raised = (await (await raise(request, item.id)).json()) as { id: number };

    expect((await edit(request, item, { isActive: false })).status()).toBe(200);

    expect(await publicNames(request)).not.toContain(item.name);
    expect((await listAll(request)).find((entry) => entry.id === item.id)).toMatchObject({ isActive: false, requestCount: 1, openRequestCount: 1 });
    const refused = await raise(request, item.id);
    expect(refused.status()).toBe(400);
    expect((await fieldErrors(refused)).subCategoryId).toEqual(['Choose an active sub-category.']);
    const detail = (await (await request.get(`${apiUrl}/api/requests/${raised.id}`, { headers: requester })).json()) as { subCategory: string };
    expect(detail.subCategory).toBe(item.name);

    expect((await edit(request, item, { isActive: true })).status()).toBe(200);
    expect(await publicNames(request)).toContain(item.name);
    expect((await raise(request, item.id)).status()).toBe(201);
  });

  test('a deactivated sub-category stays in the list filter options, marked inactive, while the pick list drops it', async ({ request }) => {
    const item = await create(request);
    await raise(request, item.id);
    expect((await edit(request, item, { isActive: false })).status()).toBe(200);

    for (const headers of [admin, requester]) {
      const response = await request.get(`${apiUrl}/api/subcategories/filter-options`, { headers });
      expect(response.status()).toBe(200);
      const options = (await response.json()) as { id: number; name: string; isActive: boolean }[];
      expect(options.find((entry) => entry.id === item.id)).toEqual({ id: item.id, name: item.name, isActive: false });
      expect(options.find((entry) => entry.id === SubCategory.Hardware)).toMatchObject({ name: 'Hardware', isActive: true });
    }

    expect(await publicNames(request)).not.toContain(item.name);
    expect((await request.get(`${apiUrl}/api/subcategories/filter-options`)).status()).toBe(401);

    const filtered = await request.get(`${apiUrl}/api/requests/all?subCategoryId=${item.id}`, { headers: admin });
    expect(filtered.status()).toBe(200);
    expect(((await filtered.json()) as { totalCount: number }).totalCount).toBe(1);
  });

  test('deleting a sub-category that requests use deactivates it instead; one nobody used is removed', async ({ request }) => {
    const used = await create(request);
    await raise(request, used.id);
    const unused = await create(request);

    const deactivated = await request.delete(`${base}/sub-categories/${used.id}`, { headers: admin });
    expect(deactivated.status()).toBe(200);
    const deactivatedBody = (await deactivated.json()) as { outcome: string; subCategory: SubView };
    expect(deactivatedBody.outcome).toBe('Deactivated');
    expect(deactivatedBody.subCategory).toMatchObject({ id: used.id, isActive: false, requestCount: 1 });
    expect((await listAll(request)).some((entry) => entry.id === used.id)).toBe(true);
    expect((await request.delete(`${base}/sub-categories/${used.id}`, { headers: admin })).status()).toBe(200);

    const removed = await request.delete(`${base}/sub-categories/${unused.id}`, { headers: admin });
    expect(await removed.json()).toMatchObject({ outcome: 'Deleted', subCategory: null });
    expect((await listAll(request)).some((entry) => entry.id === unused.id)).toBe(false);
    expect(await publicNames(request)).not.toContain(unused.name);
  });

  test('an unknown sub-category is 404 for edit and delete', async ({ request }) => {
    expect((await request.put(`${base}/sub-categories/99999`, { headers: admin, data: form() })).status()).toBe(404);
    expect((await request.delete(`${base}/sub-categories/99999`, { headers: admin })).status()).toBe(404);
  });

  test('the category can be renamed, and Requesters see the new name and description', async ({ request }) => {
    const original = (await (await request.get(`${base}/category`, { headers: admin })).json()) as CategoryView;
    expect(original).toMatchObject({ name: 'IT Support', isActive: true });
    expect(original.activeSubCategoryCount).toBeGreaterThanOrEqual(9);

    try {
      const saved = await request.put(`${base}/category`, { headers: admin, data: { name: `  IT Services ${run} `, description: 'Everything to do with IT.', isActive: true } });
      expect(saved.status()).toBe(200);
      expect(await saved.json()).toMatchObject({ name: `IT Services ${run}`, description: 'Everything to do with IT.' });

      const seen = await request.get(`${apiUrl}/api/category`, { headers: requester });
      expect(await seen.json()).toEqual({ name: `IT Services ${run}`, description: 'Everything to do with IT.' });

      const detail = (await (await request.post(`${apiUrl}/api/requests`, { headers: requester, data: { title: 'Category name check', description: 'Raised by the catalogue tests.', subCategoryId: SubCategory.PasswordReset } })).json()) as { category: string };
      expect(detail.category).toBe(`IT Services ${run}`);
    } finally {
      await request.put(`${base}/category`, { headers: admin, data: { name: original.name, description: original.description, isActive: true } });
    }

    expect(await (await request.get(`${apiUrl}/api/category`, { headers: requester })).json()).toMatchObject({ name: 'IT Support' });
  });

  test('the category needs a name and a description', async ({ request }) => {
    const response = await request.put(`${base}/category`, { headers: admin, data: { name: ' ', description: '', isActive: true } });

    expect(response.status()).toBe(400);
    const errors = await fieldErrors(response);
    expect(errors.name).toEqual(['Name is required.']);
    expect(errors.description).toEqual(['Description is required.']);
  });

  test('the category cannot be deactivated while it has active sub-categories', async ({ request }) => {
    const category = (await (await request.get(`${base}/category`, { headers: admin })).json()) as CategoryView;

    const response = await request.put(`${base}/category`, { headers: admin, data: { name: category.name, description: category.description, isActive: false } });

    expect(response.status()).toBe(409);
    const errors = await fieldErrors(response);
    expect(errors.isActive?.[0]).toMatch(/^IT Support still has \d+ active sub-categories\./);
    const after = (await (await request.get(`${base}/category`, { headers: admin })).json()) as CategoryView;
    expect(after.isActive).toBe(true);
  });

  test('every change is in the change log with who made it', async ({ request }) => {
    const item = await create(request, { name: `Pw Logged ${run}` });
    await edit(request, item, { defaultPriority: 'High', requiresApproval: true });
    await request.delete(`${base}/sub-categories/${item.id}`, { headers: admin });

    const audit = (await (await request.get(`${base}/audit`, { headers: admin })).json()) as { action: string; actorName: string; detail: string }[];
    const mine = audit.filter((entry) => entry.detail?.includes(`Pw Logged ${run}`));

    expect(mine.map((entry) => entry.action)).toEqual(['SubCategoryDeleted', 'SubCategoryUpdated', 'SubCategoryCreated']);
    expect(mine[1].detail).toContain('default priority Medium to High');
    expect(mine[1].detail).toContain('approval no to yes');
    expect(mine.every((entry) => entry.actorName === 'Asha Admin')).toBe(true);
  });
});
