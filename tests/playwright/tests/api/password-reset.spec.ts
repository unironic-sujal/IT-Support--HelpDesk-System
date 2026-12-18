import { APIRequestContext, APIResponse, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, users } from '../support/env';
import { bodyOf, mailsWith, resetTokenIn, waitForMailTo } from '../support/mail';

/**
 * "I forgot my password": a link by email that works once. These tests make their own accounts, never change a seeded one, and
 * give every test its own client address, because asking for a link and using one share an allowance of 5 a minute per address.
 */
const run = Date.now().toString(36);
const subject = 'Reset your HelpDesk password';
const first = 'First_Pass_1!';
const mine = 'Mine_Pass_2@';
const usedMessage = 'This link has expired or has already been used. Ask for a new one.';
let counter = 0;
let admin: Record<string, string>;

interface Person {
  id: number;
  email: string;
}

async function makePerson(request: APIRequestContext, isActive = true): Promise<Person> {
  const email = `pwr.${run}.${++counter}@helpdesk.local`;
  const response = await request.post(`${apiUrl}/api/admin/users`, {
    headers: admin,
    data: {
      fullName: `Pwr Person ${run} ${counter}`,
      email,
      role: 'Requester',
      department: 'Testing',
      reportingManagerId: null,
      password: first,
      isActive,
    },
  });
  expect(response.status(), await response.text()).toBe(201);
  return { id: ((await response.json()) as { id: number }).id, email };
}

const ask = (request: APIRequestContext, email: string, ip: string) =>
  request.post(`${apiUrl}/api/auth/forgot-password`, { data: { email }, headers: { 'X-Forwarded-For': ip } });

const choose = (request: APIRequestContext, token: string, newPassword: string, ip: string) =>
  request.post(`${apiUrl}/api/auth/reset-password`, { data: { token, newPassword }, headers: { 'X-Forwarded-For': ip } });

const signIn = (request: APIRequestContext, email: string, password: string, ip: string) =>
  request.post(`${apiUrl}/api/auth/login`, { data: { email, password }, headers: { 'X-Forwarded-For': ip } });

/** The token in the email the person was sent. */
async function tokenSentTo(request: APIRequestContext, person: Person): Promise<string> {
  const [mail] = await waitForMailTo(request, person.email, subject);
  return resetTokenIn(await bodyOf(request, mail));
}

async function tokenOf(response: APIResponse): Promise<string> {
  expect(response.status(), await response.text()).toBe(200);
  return ((await response.json()) as { accessToken: string }).accessToken;
}

test.beforeAll(async ({ playwright }) => {
  const request = await playwright.request.newContext();
  admin = bearer(await loginAs(request, users.admin, '10.110.0.1'));
  await request.dispose();
});

test.describe('asking for a link', () => {
  test('answers the same for an address with an account and one without, and only the first is emailed', async ({ request }) => {
    const person = await makePerson(request);
    const nobody = `nobody.${run}@helpdesk.local`;

    const unknown = await ask(request, nobody, '10.110.1.1');
    const known = await ask(request, person.email, '10.110.1.1');

    expect(unknown.status()).toBe(202);
    expect(known.status()).toBe(202);
    expect(await known.text()).toBe(await unknown.text());

    // Emails leave in the order they were queued, so once the known address has its email, an unknown one would have been sent too.
    await waitForMailTo(request, person.email, subject);
    expect(await mailsWith(request, nobody, subject)).toHaveLength(0);
  });

  test('is open without signing in', async ({ request }) => {
    const response = await ask(request, `nobody.${run}@helpdesk.local`, '10.110.1.2');

    expect(response.status()).toBe(202);
  });

  test('an account that was deactivated gets no email', async ({ request }) => {
    const gone = await makePerson(request, false);
    const person = await makePerson(request);

    expect((await ask(request, gone.email, '10.110.2.1')).status()).toBe(202);
    expect((await ask(request, person.email, '10.110.2.1')).status()).toBe(202);

    await waitForMailTo(request, person.email, subject);
    expect(await mailsWith(request, gone.email, subject)).toHaveLength(0);
  });

  test('asking again within two minutes does not send a second email', async ({ request }) => {
    const person = await makePerson(request);
    const other = await makePerson(request);

    expect((await ask(request, person.email, '10.110.3.1')).status()).toBe(202);
    expect((await ask(request, person.email, '10.110.3.1')).status()).toBe(202);
    expect((await ask(request, other.email, '10.110.3.1')).status()).toBe(202);

    await waitForMailTo(request, other.email, subject);
    expect(await mailsWith(request, person.email, subject)).toHaveLength(1);
  });

  test('refuses something that is not an email address, with a field error', async ({ request }) => {
    const bad = await ask(request, 'not-an-address', '10.110.3.2');
    expect(bad.status()).toBe(400);
    expect((await bad.json()).errors.email?.[0]).toBe('Enter a valid email address.');

    const empty = await ask(request, '', '10.110.3.2');
    expect(empty.status()).toBe(400);
    expect((await empty.json()).errors.email?.[0]).toBe('Email is required.');
  });

  test('the email is about resetting, names how long the link works and carries a link without a query string', async ({ request }) => {
    const person = await makePerson(request);
    await ask(request, person.email, '10.110.3.3');

    const [mail] = await waitForMailTo(request, person.email, subject);
    const body = await bodyOf(request, mail);

    expect(body).toContain('30 minutes');
    expect(body).toContain('works once');
    expect(body).toContain('Choose a new password');
    expect(body).toMatch(/reset-password#token=[A-Za-z0-9_-]{43}/);
    expect(body).not.toContain('reset-password?');
    expect(body).not.toContain('You need to sign in to see the request');
  });
});

test.describe('choosing a password with the link', () => {
  test('sets the new password, ends the old one, clears the first-password flag and works once', async ({ request }) => {
    const person = await makePerson(request);
    await ask(request, person.email, '10.110.4.1');
    const token = await tokenSentTo(request, person);

    const done = await choose(request, token, mine, '10.110.4.1');
    expect(done.status(), await done.text()).toBe(204);

    expect((await signIn(request, person.email, first, '10.110.4.2')).status()).toBe(401);
    const signedIn = await signIn(request, person.email, mine, '10.110.4.2');
    expect(signedIn.status()).toBe(200);
    expect((await signedIn.json()).user.mustChangePassword).toBe(false);

    const again = await choose(request, token, 'Another_Pass_3#', '10.110.4.1');
    expect(again.status()).toBe(400);
    expect((await again.json()).errors.token?.[0]).toBe(usedMessage);
    expect((await signIn(request, person.email, mine, '10.110.4.2')).status()).toBe(200);
  });

  test('a link that never existed gets the same answer as one that was used', async ({ request }) => {
    const person = await makePerson(request);
    await ask(request, person.email, '10.110.5.1');
    const token = await tokenSentTo(request, person);
    expect((await choose(request, token, mine, '10.110.5.1')).status()).toBe(204);

    const used = await choose(request, token, mine, '10.110.5.1');
    const invented = await choose(request, 'x'.repeat(43), mine, '10.110.5.1');

    expect(used.status()).toBe(400);
    expect(invented.status()).toBe(400);
    expect((await invented.json()).errors.token?.[0]).toBe((await used.json()).errors.token?.[0]);
  });

  test('every session that was open ends at once', async ({ request }) => {
    const person = await makePerson(request);
    const open = await tokenOf(await signIn(request, person.email, first, '10.110.6.1'));
    expect((await request.get(`${apiUrl}/api/auth/me`, { headers: bearer(open) })).status()).toBe(200);

    await ask(request, person.email, '10.110.6.2');
    expect((await choose(request, await tokenSentTo(request, person), mine, '10.110.6.2')).status()).toBe(204);

    expect((await request.get(`${apiUrl}/api/auth/me`, { headers: bearer(open) })).status()).toBe(401);
  });

  test('a locked account can sign in again with the new password', async ({ request }) => {
    const person = await makePerson(request);
    for (let attempt = 1; attempt <= 5; attempt++) {
      await signIn(request, person.email, 'Wrong_Pass_9!', '10.110.7.1');
    }
    const locked = await signIn(request, person.email, first, '10.110.7.1');
    expect(locked.status()).toBe(403);
    expect((await locked.json()).detail).toContain('locked');

    await ask(request, person.email, '10.110.7.2');
    expect((await choose(request, await tokenSentTo(request, person), mine, '10.110.7.2')).status()).toBe(204);

    expect((await signIn(request, person.email, mine, '10.110.7.1')).status()).toBe(200);
  });

  test('a password the rules refuse leaves the link working', async ({ request }) => {
    const person = await makePerson(request);
    await ask(request, person.email, '10.110.8.1');
    const token = await tokenSentTo(request, person);

    const weak = await choose(request, token, 'weakpass', '10.110.8.1');
    expect(weak.status()).toBe(400);
    expect((await weak.json()).errors.newPassword?.[0]).toBe('Password needs an upper case letter.');
    expect((await signIn(request, person.email, first, '10.110.8.2')).status()).toBe(200);

    expect((await choose(request, token, mine, '10.110.8.1')).status()).toBe(204);
    expect((await signIn(request, person.email, mine, '10.110.8.2')).status()).toBe(200);
  });

  test('refuses a missing token with a field error', async ({ request }) => {
    const response = await choose(request, '', mine, '10.110.8.3');

    expect(response.status()).toBe(400);
    expect((await response.json()).errors.token).toBeTruthy();
  });

  test('leaves one line in the Admin audit trail, with neither the password nor the token', async ({ request }) => {
    const person = await makePerson(request);
    await ask(request, person.email, '10.110.9.1');
    const token = await tokenSentTo(request, person);
    expect((await choose(request, token, mine, '10.110.9.1')).status()).toBe(204);

    const trail = await request.get(`${apiUrl}/api/admin/users/${person.id}/audit`, { headers: admin });
    expect(trail.status()).toBe(200);
    const entries = (await trail.json()) as { action: string; actorName: string | null; detail: string | null }[];
    const reset = entries.filter((entry) => entry.action === 'PasswordReset');

    expect(reset).toHaveLength(1);
    expect(reset[0].actorName).toContain('Pwr Person');
    expect(JSON.stringify(reset)).not.toContain(token);
    expect(JSON.stringify(reset)).not.toContain(mine);
  });
});

test.describe('limits', () => {
  test('the sixth call in a minute from one address is refused, for asking and for choosing, and sign-in is not affected', async ({
    request,
  }) => {
    const nobody = `nobody.${run}@helpdesk.local`;
    const ip = '10.110.10.1';

    for (let count = 1; count <= 5; count++) {
      expect((await ask(request, nobody, ip)).status()).toBe(202);
    }
    const sixth = await ask(request, nobody, ip);
    expect(sixth.status()).toBe(429);
    expect(sixth.headers()['retry-after']).toBeTruthy();
    expect((await sixth.json()).detail).toContain('Wait a minute');

    expect((await choose(request, 'x'.repeat(43), mine, ip)).status()).toBe(429);
    expect((await signIn(request, users.admin.email, users.admin.password, ip)).status()).toBe(200);
  });
});
