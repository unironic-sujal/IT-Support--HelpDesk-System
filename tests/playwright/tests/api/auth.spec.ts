import { APIRequestContext, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, users } from '../support/env';

const wrongPassword = 'Wrong_Pass_1!';

function attempt(request: APIRequestContext, email: string, password: string, clientIp: string) {
  return request.post(`${apiUrl}/api/auth/login`, {
    data: { email, password },
    headers: { 'X-Forwarded-For': clientIp },
  });
}

test.describe('login', () => {
  test('returns a token and the user, never any password data', async ({ request }) => {
    const response = await attempt(request, users.requester.email, users.requester.password, '10.10.0.1');

    expect(response.status()).toBe(200);
    const body = await response.json();
    expect(body.accessToken).toBeTruthy();
    expect(body.user).toMatchObject({ email: users.requester.email, role: 'Requester' });
    expect(body.user.mustChangePassword).toBe(false);
    expect(JSON.stringify(body).replace('mustChangePassword', '').toLowerCase()).not.toContain('password');
  });

  test('gives the same generic 401 for a wrong password and an unknown email', async ({ request }) => {
    const wrong = await attempt(request, users.requester.email, wrongPassword, '10.10.0.1');
    const unknown = await attempt(request, 'nobody@helpdesk.local', wrongPassword, '10.10.0.1');

    expect(wrong.status()).toBe(401);
    expect(unknown.status()).toBe(401);
    expect((await wrong.json()).detail).toBe('Invalid email or password.');
    expect((await unknown.json()).detail).toBe('Invalid email or password.');
  });

  test('rejects empty input with field errors and a trace id', async ({ request }) => {
    const response = await attempt(request, '', '', '10.10.0.1');

    expect(response.status()).toBe(400);
    const body = await response.json();
    expect(body.errors.email).toBeTruthy();
    expect(body.errors.password).toBeTruthy();
    expect(body.traceId).toBeTruthy();
  });

  test('locks the account after 5 failed logins and refuses the correct password', async ({ request }) => {
    const lockIp = '10.10.0.2';

    for (let count = 1; count <= 4; count++) {
      expect((await attempt(request, users.lockUser.email, wrongPassword, lockIp)).status()).toBe(401);
    }

    const fifth = await attempt(request, users.lockUser.email, wrongPassword, lockIp);
    expect(fifth.status()).toBe(403);
    expect((await fifth.json()).detail).toContain('locked');

    const correct = await attempt(request, users.lockUser.email, users.lockUser.password, lockIp);
    expect(correct.status()).toBe(403);
  });

  test('answers 429 after too many login attempts from one client', async ({ request }) => {
    const statuses: number[] = [];

    for (let count = 1; count <= 12; count++) {
      const response = await attempt(request, 'nobody@helpdesk.local', wrongPassword, '10.10.0.3');
      statuses.push(response.status());
    }

    expect(statuses.slice(0, 10).every((status) => status === 401)).toBe(true);
    expect(statuses.slice(10)).toEqual([429, 429]);
  });
});

test.describe('current user and headers', () => {
  test('/api/auth/me needs a token and then returns the user', async ({ request }) => {
    const anonymous = await request.get(`${apiUrl}/api/auth/me`);
    expect(anonymous.status()).toBe(401);

    const token = await loginAs(request, users.requester, '10.10.0.4');
    const me = await request.get(`${apiUrl}/api/auth/me`, { headers: bearer(token) });

    expect(me.status()).toBe(200);
    expect((await me.json()).email).toBe(users.requester.email);
  });

  test('sends the security headers', async ({ request }) => {
    const response = await request.get(`${apiUrl}/health`);
    const headers = response.headers();

    expect(headers['x-content-type-options']).toBe('nosniff');
    expect(headers['x-frame-options']).toBe('DENY');
    expect(headers['referrer-policy']).toBe('no-referrer');
  });
});