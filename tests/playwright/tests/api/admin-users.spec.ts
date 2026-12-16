import { APIRequestContext, APIResponse, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { validHardwareRequest } from '../support/data';
import { apiUrl, users } from '../support/env';
import { raiseAssigned } from '../support/workflow';

interface UserView {
  id: number;
  fullName: string;
  email: string;
  role: string;
  department: string | null;
  isActive: boolean;
  reportingManagerId: number | null;
  reportingManagerName: string | null;
  isLocked: boolean;
  failedAttempts: number;
  maxFailedAttempts: number;
  mustChangePassword: boolean;
}

const run = Date.now().toString(36);
const strong = 'Temp_Pass_9#';
let counter = 0;
let admin: Record<string, string>;

const base = `${apiUrl}/api/admin/users`;

async function create(request: APIRequestContext, overrides: Record<string, unknown> = {}): Promise<{ user: UserView; email: string; password: string }> {
  const email = `pw.${run}.${++counter}@helpdesk.local`;
  const body = { fullName: `Pw User ${counter}`, email, role: 'Requester', department: 'Testing', reportingManagerId: null, password: strong, isActive: true, ...overrides };
  const response = await request.post(base, { headers: admin, data: body });
  expect(response.status(), await response.text()).toBe(201);
  return { user: (await response.json()) as UserView, email: body.email as string, password: body.password as string };
}

const login = (request: APIRequestContext, email: string, password: string, ip: string) =>
  request.post(`${apiUrl}/api/auth/login`, { data: { email, password }, headers: { 'X-Forwarded-For': ip } });

/** A first password is only for the first sign-in: this signs in with it and chooses a password of the person's own, as they would. */
async function settle(request: APIRequestContext, email: string, first: string, ip: string): Promise<{ token: string; password: string }> {
  const own = 'Mine_Pass_2@x';
  const signedIn = await login(request, email, first, ip);
  expect(signedIn.status()).toBe(200);
  const changed = await request.post(`${apiUrl}/api/auth/change-password`, {
    headers: { ...bearer((await signedIn.json()).accessToken), 'X-Forwarded-For': ip },
    data: { currentPassword: first, newPassword: own },
  });
  expect(changed.status(), await changed.text()).toBe(200);
  return { token: (await changed.json()).accessToken, password: own };
}

const update = (request: APIRequestContext, user: UserView, overrides: Record<string, unknown> = {}) =>
  request.put(`${base}/${user.id}`, {
    headers: admin,
    data: { fullName: user.fullName, email: user.email, role: user.role, department: user.department, reportingManagerId: user.reportingManagerId, isActive: user.isActive, ...overrides },
  });

async function errors(response: APIResponse): Promise<Record<string, string[]>> {
  return ((await response.json()).errors ?? {}) as Record<string, string[]>;
}

test.beforeAll(async ({ playwright }) => {
  const request = await playwright.request.newContext();
  admin = bearer(await loginAs(request, users.admin, '10.102.0.1'));
  await request.dispose();
});

test.describe('Admin user management', () => {
  test('only an Admin may use any user-management endpoint', async ({ request }) => {
    const requester = bearer(await loginAs(request, users.requester, '10.102.1.1'));
    const assignee = bearer(await loginAs(request, users.assignee, '10.102.1.2'));
    const calls: [string, string, object?][] = [
      ['GET', base],
      ['GET', `${base}/summary`],
      ['GET', `${base}/options`],
      ['GET', `${base}/1`],
      ['POST', base, { fullName: 'X Y', email: 'x@y.local', role: 'Requester', password: strong }],
      ['PUT', `${base}/1`, { fullName: 'X Y', email: 'x@y.local', role: 'Requester', isActive: true }],
      ['POST', `${base}/1/unlock`, {}],
      ['POST', `${base}/1/password`, { newPassword: strong }],
      ['GET', `${base}/1/audit`],
    ];

    for (const [method, url, data] of calls) {
      expect((await request.fetch(url, { method, data })).status(), `${method} ${url} anonymous`).toBe(401);
      for (const headers of [requester, assignee]) {
        expect((await request.fetch(url, { method, headers, data })).status(), `${method} ${url} as non-admin`).toBe(403);
      }
    }
  });

  test('creates a user who can sign in with the first password, and never sends a password back', async ({ request }) => {
    const { user, email, password } = await create(request, { fullName: 'Tess Newcomer', department: 'Finance', role: 'Assignee' });

    expect(user).toMatchObject({ fullName: 'Tess Newcomer', role: 'Assignee', department: 'Finance', isActive: true, isLocked: false, mustChangePassword: true });
    expect(JSON.stringify(user)).not.toContain(password);
    expect(JSON.stringify(user).toLowerCase()).not.toContain('hash');

    const response = await login(request, email, password, '10.102.2.1');
    expect(response.status()).toBe(200);
    expect((await response.json()).user).toMatchObject({ role: 'Assignee', mustChangePassword: true });

    const fetched = await request.get(`${base}/${user.id}`, { headers: admin });
    expect(JSON.stringify(await fetched.json()).toLowerCase()).not.toContain('hash');
  });

  test('a duplicate email is 409 with a field error, whatever the letter case', async ({ request }) => {
    const { email } = await create(request);

    const duplicate = await request.post(base, { headers: admin, data: { fullName: 'Another One', email: email.toUpperCase(), role: 'Requester', password: strong } });

    expect(duplicate.status()).toBe(409);
    expect((await errors(duplicate)).email).toEqual(['Another user already has this email address.']);
  });

  test('refuses a weak password, a bad email, an unknown role and a blank name with field errors', async ({ request }) => {
    const send = (data: object) => request.post(base, { headers: admin, data });
    const valid = { fullName: 'Valid Name', email: `pw.${run}.bad@helpdesk.local`, role: 'Requester', password: strong };

    expect((await errors(await send({ ...valid, password: 'password' }))).password?.[0]).toBe('Password needs an upper case letter.');
    expect((await errors(await send({ ...valid, password: 'Sh0rt!' }))).password?.[0]).toBe('Password must be at least 8 characters.');
    expect((await errors(await send({ ...valid, email: 'not-an-email' }))).email).toBeTruthy();
    expect((await errors(await send({ ...valid, role: 'Manager' }))).role).toBeTruthy();
    expect((await errors(await send({ ...valid, fullName: ' ' }))).fullName).toBeTruthy();
    expect((await send({ ...valid, reportingManagerId: 999999 })).status()).toBe(400);
  });

  test('lists with filters and paging, and the summary matches the list', async ({ request }) => {
    await create(request, { role: 'Assignee' });
    const inactive = await create(request, { isActive: false });

    const assignees = (await (await request.get(`${base}?role=Assignee&pageSize=50`, { headers: admin })).json()).items as UserView[];
    expect(assignees.length).toBeGreaterThanOrEqual(4);
    expect(assignees.every((item) => item.role === 'Assignee')).toBe(true);

    const found = (await (await request.get(`${base}?search=${encodeURIComponent(inactive.email)}`, { headers: admin })).json()).items as UserView[];
    expect(found.map((item) => item.id)).toEqual([inactive.user.id]);

    const inactiveList = (await (await request.get(`${base}?isActive=false&pageSize=50`, { headers: admin })).json()).items as UserView[];
    expect(inactiveList.some((item) => item.id === inactive.user.id)).toBe(true);
    expect(inactiveList.every((item) => !item.isActive)).toBe(true);

    const page = await (await request.get(`${base}?pageSize=10&page=1`, { headers: admin })).json();
    const summary = await (await request.get(`${base}/summary`, { headers: admin })).json();
    expect(page.items.length).toBeLessThanOrEqual(10);
    expect(summary.total).toBe(page.totalCount);
    expect(summary.active + summary.inactive).toBe(summary.total);
    expect(summary.admins + summary.assignees + summary.requesters).toBe(summary.total);

    expect((await request.get(`${base}?pageSize=7`, { headers: admin })).status()).toBe(400);
    expect((await request.get(`${base}?role=Boss`, { headers: admin })).status()).toBe(400);
  });

  test('the manager options list only active people', async ({ request }) => {
    const inactive = await create(request, { isActive: false });

    const options = (await (await request.get(`${base}/options`, { headers: admin })).json()) as { id: number; fullName: string }[];

    expect(options.some((item) => item.id === inactive.user.id)).toBe(false);
    expect(options.some((item) => item.fullName === 'Meera Manager')).toBe(true);
  });

  test('an edit changes role, department and manager, and a person cannot be their own manager or in a loop', async ({ request }) => {
    const manager = (await create(request, { fullName: 'Boss Person' })).user;
    const { user } = await create(request, { reportingManagerId: manager.id });
    expect(user.reportingManagerName).toBe('Boss Person');

    const edited = await update(request, user, { fullName: 'Renamed Person', department: 'Sales', role: 'Assignee', reportingManagerId: null });
    expect(edited.status()).toBe(200);
    expect(await edited.json()).toMatchObject({ fullName: 'Renamed Person', department: 'Sales', role: 'Assignee', reportingManagerId: null });

    const self = await update(request, user, { reportingManagerId: user.id });
    expect(self.status()).toBe(400);
    expect((await errors(self)).reportingManagerId?.[0]).toBe('A user cannot be their own reporting manager.');

    // The user reports to the manager again; the manager reporting back to the user would close a circle.
    await update(request, user, { reportingManagerId: manager.id });
    const loop = await update(request, manager, { reportingManagerId: user.id });
    expect(loop.status()).toBe(400);
    expect((await errors(loop)).reportingManagerId?.[0]).toBe('That would make a loop of reporting managers.');
  });

  test('taking another person\'s email in an edit is a 409 on the email field', async ({ request }) => {
    const first = await create(request);
    const second = await create(request);

    const clash = await update(request, second.user, { email: first.email });

    expect(clash.status()).toBe(409);
    expect((await errors(clash)).email).toBeTruthy();
  });

  test('a deactivated user cannot sign in, loses a live session at once, and keeps their requests', async ({ request }) => {
    const { user, email, password: first } = await create(request, { reportingManagerId: null });
    const { token, password } = await settle(request, email, first, '10.102.3.1');
    const raised = await request.post(`${apiUrl}/api/requests`, { headers: bearer(token), data: validHardwareRequest(`Left behind ${run}`) });
    expect(raised.status()).toBe(201);
    const requestId = (await raised.json()).id as number;
    expect((await request.get(`${apiUrl}/api/requests/mine`, { headers: bearer(token) })).status()).toBe(200);

    const off = await update(request, user, { isActive: false });
    expect(off.status()).toBe(200);
    expect((await off.json()).isActive).toBe(false);

    expect((await login(request, email, password, '10.102.3.2')).status()).toBe(401);
    expect((await request.get(`${apiUrl}/api/requests/mine`, { headers: bearer(token) })).status()).toBe(401);
    const visible = await request.get(`${apiUrl}/api/requests/${requestId}`, { headers: admin });
    expect(visible.status()).toBe(200);
    expect((await visible.json()).title).toBe(`Left behind ${run}`);

    expect((await update(request, user, { isActive: true })).status()).toBe(200);
    expect((await login(request, email, password, '10.102.3.3')).status()).toBe(200);
  });

  test('a role change takes effect on a live session at once', async ({ request }) => {
    const { user, email, password: first } = await create(request);
    const { token, password } = await settle(request, email, first, '10.102.4.1');
    expect((await request.get(`${apiUrl}/api/requests/mine`, { headers: bearer(token) })).status()).toBe(200);

    expect((await update(request, user, { role: 'Assignee' })).status()).toBe(200);

    expect((await request.get(`${apiUrl}/api/requests/mine`, { headers: bearer(token) })).status()).toBe(401);
    const fresh = await loginAs(request, { email, password }, '10.102.4.2');
    expect((await request.get(`${apiUrl}/api/requests/assigned`, { headers: bearer(fresh) })).status()).toBe(200);
  });

  test('an Admin cannot deactivate or demote themselves', async ({ request }) => {
    const me = (await (await request.get(`${base}?search=${users.admin.email}`, { headers: admin })).json()).items[0] as UserView;

    const off = await update(request, me, { isActive: false });
    expect(off.status()).toBe(409);
    expect((await off.json()).detail).toBe('You cannot deactivate your own account.');
    const down = await update(request, me, { role: 'Requester' });
    expect(down.status()).toBe(409);
    expect((await down.json()).detail).toBe('You cannot change your own role.');
  });

  test('an Assignee with open requests cannot be deactivated or moved to another role', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.102.6');
    const assignee = (await (await request.get(`${base}?search=${scenario.assigneeName.split(' ')[0].toLowerCase()}.assignee&role=Assignee`, { headers: admin })).json()).items[0] as UserView;

    const off = await update(request, assignee, { isActive: false });
    expect(off.status()).toBe(409);
    expect((await off.json()).detail).toMatch(/still have \d+ open request/);

    const demote = await update(request, assignee, { role: 'Requester' });
    expect(demote.status()).toBe(409);
    expect((await demote.json()).detail).toContain('change the role of');

    // Nothing changed.
    const after = (await (await request.get(`${base}/${assignee.id}`, { headers: admin })).json()) as UserView;
    expect(after).toMatchObject({ isActive: true, role: 'Assignee' });
  });

  test('a manager with an approval waiting cannot be deactivated', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.102.7.1'));
    const vpn = await request.post(`${apiUrl}/api/requests`, {
      headers: ravi,
      data: {
        title: `VPN for approval check ${run}`,
        description: 'I need to work from the client site next quarter.',
        subCategoryId: 7,
        vpnStartDate: new Date(Date.now() + 7 * 86_400_000).toISOString().slice(0, 10),
        vpnDurationMonths: 1,
        vpnReason: 'Client project that needs the internal systems.',
      },
    });
    expect(vpn.status()).toBe(201);
    const meera = (await (await request.get(`${base}?search=meera.manager`, { headers: admin })).json()).items[0] as UserView;

    const off = await update(request, meera, { isActive: false });

    expect(off.status()).toBe(409);
    expect((await off.json()).detail).toMatch(/waiting for their decision/);
  });

  test('five wrong passwords lock the account; the Admin sees it locked, unlocks it, and the user signs in at once', async ({ request }) => {
    const { user, email, password } = await create(request);
    for (let attempt = 0; attempt < 5; attempt++) {
      await login(request, email, 'Wrong_Pass_1!', '10.102.8.1');
    }
    expect((await login(request, email, password, '10.102.8.2')).status()).toBe(403);

    const locked = (await (await request.get(`${base}/${user.id}`, { headers: admin })).json()) as UserView;
    expect(locked).toMatchObject({ isLocked: true, failedAttempts: 5, maxFailedAttempts: 5 });
    const lockedList = (await (await request.get(`${base}?isLocked=true&pageSize=50`, { headers: admin })).json()).items as UserView[];
    expect(lockedList.map((item) => item.id)).toContain(user.id);

    const unlocked = await request.post(`${base}/${user.id}/unlock`, { headers: admin });
    expect(unlocked.status()).toBe(200);
    expect(await unlocked.json()).toMatchObject({ isLocked: false, failedAttempts: 0 });
    expect((await login(request, email, password, '10.102.8.3')).status()).toBe(200);
  });

  test('a new temporary password replaces the old one, unlocks the account, and is never recorded', async ({ request }) => {
    const { user, email, password } = await create(request);
    for (let attempt = 0; attempt < 5; attempt++) {
      await login(request, email, 'Wrong_Pass_1!', '10.102.9.1');
    }

    const fresh = 'Fresh_Temp_7$x';
    const set = await request.post(`${base}/${user.id}/password`, { headers: admin, data: { newPassword: fresh } });
    expect(set.status()).toBe(200);
    expect(await set.json()).toMatchObject({ isLocked: false, mustChangePassword: true });
    expect(JSON.stringify(await set.json())).not.toContain(fresh);

    expect((await login(request, email, password, '10.102.9.2')).status()).toBe(401);
    const signedIn = await login(request, email, fresh, '10.102.9.3');
    expect(signedIn.status()).toBe(200);
    expect((await signedIn.json()).user.mustChangePassword).toBe(true);

    const audit = await (await request.get(`${base}/${user.id}/audit`, { headers: admin })).json();
    expect(JSON.stringify(audit)).not.toContain(fresh);
    expect(audit[0]).toMatchObject({ action: 'PasswordSet', actorName: 'Asha Admin' });
  });

  test('a weak new password is refused and the old one keeps working', async ({ request }) => {
    const { user, email, password } = await create(request);

    const weak = await request.post(`${base}/${user.id}/password`, { headers: admin, data: { newPassword: 'weakpass' } });

    expect(weak.status()).toBe(400);
    expect((await errors(weak)).newPassword?.[0]).toBe('Password needs an upper case letter.');
    expect((await login(request, email, password, '10.102.10.1')).status()).toBe(200);
  });

  test('every Admin action on an account is in its audit trail with who and when', async ({ request }) => {
    const { user } = await create(request, { fullName: 'Audit Subject' });
    await update(request, user, { department: 'Audit Dept' });
    await request.post(`${base}/${user.id}/unlock`, { headers: admin });

    const audit = (await (await request.get(`${base}/${user.id}/audit`, { headers: admin })).json()) as { action: string; actorName: string; detail: string | null; createdAt: string }[];

    expect(audit.map((entry) => entry.action)).toEqual(['UserUnlocked', 'UserUpdated', 'UserCreated']);
    expect(audit.every((entry) => entry.actorName === 'Asha Admin')).toBe(true);
    expect(audit[1].detail).toBe('Changed department Testing to Audit Dept.');
    expect(new Date(audit[0].createdAt).getTime()).toBeGreaterThan(Date.now() - 60_000);
  });

  test('an unknown user is 404 for every action', async ({ request }) => {
    expect((await request.get(`${base}/999999`, { headers: admin })).status()).toBe(404);
    expect((await request.post(`${base}/999999/unlock`, { headers: admin })).status()).toBe(404);
    expect((await request.post(`${base}/999999/password`, { headers: admin, data: { newPassword: strong } })).status()).toBe(404);
    expect((await request.get(`${base}/999999/audit`, { headers: admin })).status()).toBe(404);
  });
});
