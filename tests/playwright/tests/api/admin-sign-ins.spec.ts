import { APIRequestContext, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, assigneeCredentials, assigneeNames, users } from '../support/env';

interface SignInLine {
  id: number;
  outcome: string;
  userName: string | null;
  email: string;
  ipAddress: string | null;
  device: string;
  createdAt: string;
}

interface SignInPage {
  items: SignInLine[];
  page: number;
  pageSize: number;
  totalCount: number;
}

const run = Date.now().toString(36);
const strong = 'Temp_Pass_9#';
const wrong = 'Guessed_Pass_1!';
const base = `${apiUrl}/api/admin/sign-ins`;
const edge = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36 Edg/140.0.0.0';
let counter = 0;
let admin: Record<string, string>;

async function makePerson(request: APIRequestContext, fullName: string) {
  const email = `signin.${run}.${++counter}@helpdesk.local`;
  const response = await request.post(`${apiUrl}/api/admin/users`, {
    headers: admin,
    data: { fullName, email, role: 'Requester', department: 'Testing', reportingManagerId: null, password: strong, isActive: true },
  });
  expect(response.status(), await response.text()).toBe(201);
  return { id: ((await response.json()) as { id: number }).id, email };
}

const attempt = (request: APIRequestContext, email: string, password: string, ip: string, userAgent = edge) =>
  request.post(`${apiUrl}/api/auth/login`, { data: { email, password }, headers: { 'X-Forwarded-For': ip, 'User-Agent': userAgent } });

async function lines(request: APIRequestContext, query: Record<string, string | number>): Promise<SignInPage> {
  const response = await request.get(base, { headers: admin, params: query });
  expect(response.status(), await response.text()).toBe(200);
  return (await response.json()) as SignInPage;
}

test.beforeAll(async ({ playwright }) => {
  const request = await playwright.request.newContext();
  admin = bearer(await loginAs(request, users.admin, '10.150.10.1'));
  await request.dispose();
});

test.describe('The sign-in history', () => {
  test('tells the Admin how each attempt ended, while the person who tries always gets the same answer', async ({ request }) => {
    const person = await makePerson(request, `Signin Person ${run}`);
    const ip = '10.150.11.1';

    expect((await attempt(request, person.email, strong, ip)).status()).toBe(200);
    const answers: unknown[] = [];
    for (let index = 0; index < 5; index++) {
      answers.push(((await (await attempt(request, person.email, wrong, ip)).json()) as { detail: string }).detail);
    }
    answers.push(((await (await attempt(request, person.email, strong, ip)).json()) as { detail: string }).detail);
    expect(new Set(answers).size).toBe(1);

    const page = await lines(request, { search: person.email });

    expect(page.items.map((item) => item.outcome)).toEqual([
      'RefusedWhileLocked', 'AccountLocked', 'WrongPassword', 'WrongPassword', 'WrongPassword', 'WrongPassword', 'SignedIn',
    ]);
    for (const item of page.items) {
      expect(item).toMatchObject({ userName: `Signin Person ${run}`, email: person.email, ipAddress: ip, device: 'Edge on Windows' });
      expect(Math.abs(Date.now() - new Date(item.createdAt).getTime())).toBeLessThan(120_000);
    }
    expect(JSON.stringify(page)).not.toContain(strong);
    expect(JSON.stringify(page)).not.toContain(wrong);

    expect((await lines(request, { search: person.email, result: 'Failed' })).totalCount).toBe(6);
    expect((await lines(request, { search: person.email, result: 'AccountLocked' })).totalCount).toBe(1);
    expect((await lines(request, { search: person.email, result: 'SignedIn', pageSize: 10, page: 2 })).items).toHaveLength(0);
  });

  test('tells an unknown address and an inactive account apart, and keeps nothing a caller wrote in the browser header', async ({ request }) => {
    const person = await makePerson(request, `Signin Inactive ${run}`);
    const off = await request.put(`${apiUrl}/api/admin/users/${person.id}`, {
      headers: admin,
      data: { fullName: `Signin Inactive ${run}`, email: person.email, role: 'Requester', department: 'Testing', reportingManagerId: null, isActive: false },
    });
    expect(off.status(), await off.text()).toBeLessThan(300);
    const stranger = `stranger.${run}@example.com`;

    expect((await attempt(request, person.email, strong, '10.150.12.1')).status()).toBe(401);
    expect((await attempt(request, stranger, wrong, '10.150.12.2', `<b>${run}</b>`)).status()).toBe(401);

    expect((await lines(request, { search: person.email })).items).toMatchObject([{ outcome: 'InactiveAccount', userName: `Signin Inactive ${run}` }]);
    expect((await lines(request, { search: stranger })).items).toMatchObject([
      { outcome: 'UnknownAccount', userName: null, email: stranger, ipAddress: '10.150.12.2', device: 'Not a browser' },
    ]);
  });

  test('can be searched by IP address and limited to days', async ({ request }) => {
    const email = `days.${run}@example.com`;
    await attempt(request, email, wrong, '10.150.13.77');
    const day = (offset: number) => new Date(Date.now() + offset * 86_400_000).toISOString().slice(0, 10);

    expect((await lines(request, { search: '10.150.13.77' })).items.map((item) => item.email)).toContain(email);
    expect((await lines(request, { search: email, from: day(-1), to: day(1) })).totalCount).toBe(1);
    expect((await lines(request, { search: email, from: day(2) })).totalCount).toBe(0);
    expect((await lines(request, { search: email, to: day(-2) })).totalCount).toBe(0);
  });

  test('counts every attempt when several come at the same moment', async ({ request }) => {
    const person = await makePerson(request, `Signin Burst ${run}`);

    await Promise.all(Array.from({ length: 8 }, (_, index) => attempt(request, person.email, wrong, `10.150.14.${index + 1}`)));

    const page = await lines(request, { search: person.email });
    expect(page.totalCount).toBe(8);
    expect(page.items.every((item) => item.outcome !== 'SignedIn')).toBe(true);
  });

  test('exports the matching lines as a CSV file and defuses an address that looks like a formula', async ({ request }) => {
    const email = `=cmd.${run}@example.com`;
    expect((await attempt(request, email, wrong, '10.150.15.1')).status()).toBe(401);

    const response = await request.get(`${base}/export`, { headers: admin, params: { search: email } });

    expect(response.status()).toBe(200);
    expect(response.headers()['content-type']).toContain('text/csv');
    expect(response.headers()['content-disposition']).toMatch(/attachment; filename=sign-in-history-\d{8}-\d{4}\.csv/);
    expect(response.headers()['x-export-rows']).toBe('1');
    const [header, row] = (await response.body()).toString('utf8').slice(1).split('\r\n');
    expect(header).toBe('When (UTC),Result,Person,Email,IP address,Device');
    expect(row).toContain(`"UnknownAccount",,"'${email}","10.150.15.1","Edge on Windows"`);
  });

  test('refuses a bad filter with field errors', async ({ request }) => {
    for (const [query, field] of [
      [{ result: 'Hacked' }, 'result'],
      [{ result: '1' }, 'result'],
      [{ pageSize: 7 }, 'pageSize'],
      [{ from: '2026-12-05', to: '2026-12-01' }, 'to'],
      [{ search: 'x'.repeat(101) }, 'search'],
    ] as const) {
      const response = await request.get(base, { headers: admin, params: query });
      expect(response.status(), JSON.stringify(query)).toBe(400);
      expect(Object.keys(((await response.json()) as { errors: Record<string, string[]> }).errors), JSON.stringify(query)).toContain(field);
    }
  });

  test('is for Admins only, and not cached', async ({ request }) => {
    const requester = bearer(await loginAs(request, users.requester, '10.150.16.1'));
    const assignee = bearer(await loginAs(request, assigneeCredentials(assigneeNames[0]), '10.150.16.2'));

    for (const path of [base, `${base}/export`]) {
      expect((await request.get(path)).status(), `${path} signed out`).toBe(401);
      expect((await request.get(path, { headers: requester })).status(), `${path} Requester`).toBe(403);
      expect((await request.get(path, { headers: assignee })).status(), `${path} Assignee`).toBe(403);
    }

    expect((await request.get(base, { headers: admin })).headers()['cache-control']).toContain('no-store');
  });
});
