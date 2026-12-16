import { APIRequestContext, APIResponse, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { validHardwareRequest } from '../support/data';
import { apiUrl, users } from '../support/env';

/**
 * A first or temporary password is one an Admin chose, so the person has to choose their own before anything else. These
 * tests make their own accounts and never change the password of a seeded one.
 */
const run = Date.now().toString(36);
const first = 'First_Pass_1!';
const mine = 'Mine_Pass_2@';
const other = 'Other_Pass_3#';
let counter = 0;
let admin: Record<string, string>;

interface Person {
  id: number;
  email: string;
  fullName: string;
}

async function makePerson(request: APIRequestContext): Promise<Person> {
  const email = `pwc.${run}.${++counter}@helpdesk.local`;
  const fullName = `Pwc Person ${run} ${counter}`;
  const response = await request.post(`${apiUrl}/api/admin/users`, {
    headers: admin,
    data: { fullName, email, role: 'Requester', department: 'Testing', reportingManagerId: null, password: first, isActive: true },
  });
  expect(response.status(), await response.text()).toBe(201);
  return { id: ((await response.json()) as { id: number }).id, email, fullName };
}

const signIn = (request: APIRequestContext, email: string, password: string, ip: string) =>
  request.post(`${apiUrl}/api/auth/login`, { data: { email, password }, headers: { 'X-Forwarded-For': ip } });

const change = (request: APIRequestContext, token: string, currentPassword: string, newPassword: string, ip: string) =>
  request.post(`${apiUrl}/api/auth/change-password`, {
    headers: { ...bearer(token), 'X-Forwarded-For': ip },
    data: { currentPassword, newPassword },
  });

async function tokenOf(response: APIResponse): Promise<string> {
  expect(response.status(), await response.text()).toBe(200);
  return ((await response.json()) as { accessToken: string }).accessToken;
}

const status = async (request: APIRequestContext, token: string, path = '/api/requests/mine') =>
  (await request.get(`${apiUrl}${path}`, { headers: bearer(token) })).status();

const raiseOne = (request: APIRequestContext, token: string, title: string) =>
  request.post(`${apiUrl}/api/requests`, { headers: bearer(token), data: validHardwareRequest(title) });

test.beforeAll(async ({ playwright }) => {
  const request = await playwright.request.newContext();
  admin = bearer(await loginAs(request, users.admin, '10.109.0.1'));
  await request.dispose();
});

test.describe('Choosing your own password', () => {
  test('an account with a first password can only read who it is and choose a password, until it does', async ({ request }) => {
    const person = await makePerson(request);
    const token = await tokenOf(await signIn(request, person.email, first, '10.109.1.1'));
    const me = await request.get(`${apiUrl}/api/auth/me`, { headers: bearer(token) });
    expect(me.status()).toBe(200);
    expect(await me.json()).toMatchObject({ email: person.email, mustChangePassword: true });

    const list = await request.get(`${apiUrl}/api/requests/mine`, { headers: bearer(token) });
    expect(list.status()).toBe(403);
    expect(await list.json()).toMatchObject({ code: 'password_change_required' });
    const raise = await raiseOne(request, token, `Too early ${run}`);
    expect(raise.status()).toBe(403);
    expect((await raise.json()).code).toBe('password_change_required');

    const changed = await change(request, token, first, mine, '10.109.1.2');
    expect(changed.status(), await changed.text()).toBe(200);
    const body = await changed.json();
    expect(body.user).toMatchObject({ email: person.email, mustChangePassword: false });
    expect(JSON.stringify(body)).not.toContain(mine);

    expect(await status(request, body.accessToken)).toBe(200);
    expect((await raiseOne(request, body.accessToken, `After choosing ${run} ${person.id}`)).status()).toBe(201);
  });

  test('the token used to choose the password stops working at once, and the old password no longer signs in', async ({ request }) => {
    const person = await makePerson(request);
    const token = await tokenOf(await signIn(request, person.email, first, '10.109.2.1'));

    const fresh = await tokenOf(await change(request, token, first, mine, '10.109.2.2'));

    expect((await request.get(`${apiUrl}/api/auth/me`, { headers: bearer(token) })).status()).toBe(401);
    expect(await status(request, fresh)).toBe(200);
    expect((await signIn(request, person.email, first, '10.109.2.3')).status()).toBe(401);
    const again = await signIn(request, person.email, mine, '10.109.2.4');
    expect(again.status()).toBe(200);
    expect((await again.json()).user.mustChangePassword).toBe(false);
  });

  test('a change of your own accord also ends your other sessions, and keeps the one you used', async ({ request }) => {
    const person = await makePerson(request);
    const settled = await tokenOf(
      await change(request, await tokenOf(await signIn(request, person.email, first, '10.109.3.1')), first, mine, '10.109.3.2'),
    );
    const elsewhere = await tokenOf(await signIn(request, person.email, mine, '10.109.3.3'));
    expect(await status(request, elsewhere)).toBe(200);

    const next = await tokenOf(await change(request, settled, mine, other, '10.109.3.4'));

    expect(await status(request, elsewhere)).toBe(401);
    expect(await status(request, settled)).toBe(401);
    expect(await status(request, next)).toBe(200);
    expect((await signIn(request, person.email, other, '10.109.3.5')).status()).toBe(200);
  });

  test('refuses a wrong current password, a weak password and the same password with field errors, and changes nothing', async ({
    request,
  }) => {
    const person = await makePerson(request);
    const token = await tokenOf(await signIn(request, person.email, first, '10.109.4.1'));

    const wrong = await change(request, token, 'Wrong_Pass_9!', mine, '10.109.4.2');
    expect(wrong.status()).toBe(400);
    expect((await wrong.json()).errors.currentPassword?.[0]).toBe('The current password is not correct.');

    const weak = await change(request, token, first, 'weakpass', '10.109.4.3');
    expect(weak.status()).toBe(400);
    expect((await weak.json()).errors.newPassword?.[0]).toBe('Password needs an upper case letter.');

    const same = await change(request, token, first, first, '10.109.4.4');
    expect(same.status()).toBe(400);
    expect((await same.json()).errors.newPassword?.[0]).toBe('Choose a password that is different from your current one.');

    const empty = await change(request, token, '', '', '10.109.4.5');
    expect(empty.status()).toBe(400);
    expect((await empty.json()).errors.currentPassword).toBeTruthy();

    expect((await request.get(`${apiUrl}/api/auth/me`, { headers: bearer(token) })).status()).toBe(200);
    const stillFirst = await signIn(request, person.email, first, '10.109.4.6');
    expect(stillFirst.status()).toBe(200);
    expect((await stillFirst.json()).user.mustChangePassword).toBe(true);
  });

  test('five wrong current passwords lock the account like five wrong sign-ins, and an Admin unlocks it', async ({ request }) => {
    const person = await makePerson(request);
    const token = await tokenOf(await signIn(request, person.email, first, '10.109.5.1'));

    for (let attempt = 1; attempt <= 4; attempt++) {
      expect((await change(request, token, 'Wrong_Pass_9!', mine, '10.109.5.2')).status()).toBe(400);
    }
    const fifth = await change(request, token, 'Wrong_Pass_9!', mine, '10.109.5.2');
    expect(fifth.status()).toBe(403);
    expect((await fifth.json()).detail).toContain('locked');

    expect((await change(request, token, first, mine, '10.109.5.3')).status()).toBe(403);
    expect((await signIn(request, person.email, first, '10.109.5.4')).status()).toBe(403);

    expect((await request.post(`${apiUrl}/api/admin/users/${person.id}/unlock`, { headers: admin })).status()).toBe(200);
    expect((await signIn(request, person.email, first, '10.109.5.5')).status()).toBe(200);
  });

  test('a temporary password set by an Admin ends open sessions and has to be replaced again', async ({ request }) => {
    const person = await makePerson(request);
    const settled = await tokenOf(
      await change(request, await tokenOf(await signIn(request, person.email, first, '10.109.6.1')), first, mine, '10.109.6.2'),
    );
    expect(await status(request, settled)).toBe(200);

    const set = await request.post(`${apiUrl}/api/admin/users/${person.id}/password`, { headers: admin, data: { newPassword: other } });
    expect(set.status()).toBe(200);
    expect(await set.json()).toMatchObject({ mustChangePassword: true });

    expect(await status(request, settled)).toBe(401);
    const signedIn = await signIn(request, person.email, other, '10.109.6.3');
    expect(signedIn.status()).toBe(200);
    const body = await signedIn.json();
    expect(body.user.mustChangePassword).toBe(true);
    expect(await status(request, body.accessToken)).toBe(403);
  });

  test('the Users list shows who still has to choose a password, and the audit log records the choice without the password', async ({
    request,
  }) => {
    const person = await makePerson(request);
    const listed = async () =>
      (
        (await (await request.get(`${apiUrl}/api/admin/users`, { headers: admin, params: { search: person.email } })).json()).items as {
          mustChangePassword: boolean;
        }[]
      )[0];
    expect((await listed()).mustChangePassword).toBe(true);

    await tokenOf(
      await change(request, await tokenOf(await signIn(request, person.email, first, '10.109.7.1')), first, mine, '10.109.7.2'),
    );

    expect((await listed()).mustChangePassword).toBe(false);
    const audit = (await (await request.get(`${apiUrl}/api/admin/users/${person.id}/audit`, { headers: admin })).json()) as {
      action: string;
      detail: string | null;
      actorName: string;
    }[];
    const line = audit.find((entry) => entry.action === 'PasswordChanged')!;
    expect(line).toMatchObject({ actorName: person.fullName, detail: 'Chose their own password in place of the one an Admin set.' });
    expect(JSON.stringify(audit)).not.toContain(mine);
    expect(JSON.stringify(audit)).not.toContain(first);

    const log = await request.get(`${apiUrl}/api/admin/audit`, {
      headers: admin,
      params: { action: 'PasswordChanged', search: person.fullName },
    });
    expect(log.status()).toBe(200);
    expect((await log.json()).items).toHaveLength(1);
  });

  test('the seeded demo accounts are not asked to choose a password', async ({ request }) => {
    const response = await signIn(request, users.requester.email, users.requester.password, '10.109.8.1');

    expect(response.status()).toBe(200);
    expect((await response.json()).user.mustChangePassword).toBe(false);
  });
});

test.describe('Signing out', () => {
  test('ends that token on the server, and only that one', async ({ request }) => {
    const person = await makePerson(request);
    const settled = await tokenOf(
      await change(request, await tokenOf(await signIn(request, person.email, first, '10.109.9.1')), first, mine, '10.109.9.2'),
    );
    const second = await tokenOf(await signIn(request, person.email, mine, '10.109.9.3'));

    const out = await request.post(`${apiUrl}/api/auth/logout`, { headers: bearer(settled) });

    expect(out.status()).toBe(204);
    expect(await status(request, settled)).toBe(401);
    expect(await status(request, second)).toBe(200);
    expect((await request.post(`${apiUrl}/api/auth/logout`, { headers: bearer(settled) })).status()).toBe(401);
  });

  test('needs a token', async ({ request }) => {
    expect((await request.post(`${apiUrl}/api/auth/logout`)).status()).toBe(401);
    expect(
      (await request.post(`${apiUrl}/api/auth/change-password`, { data: { currentPassword: first, newPassword: mine } })).status(),
    ).toBe(401);
  });

  test('is open to an account that still has to choose a password', async ({ request }) => {
    const person = await makePerson(request);
    const token = await tokenOf(await signIn(request, person.email, first, '10.109.10.1'));

    expect((await request.post(`${apiUrl}/api/auth/logout`, { headers: bearer(token) })).status()).toBe(204);
    expect((await request.get(`${apiUrl}/api/auth/me`, { headers: bearer(token) })).status()).toBe(401);
  });
});
