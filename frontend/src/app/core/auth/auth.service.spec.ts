import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthService, SESSION_STORAGE_KEY } from './auth.service';

@Component({ template: '' })
class BlankPage {}

const ravi = {
  id: 3,
  email: 'ravi.requester@helpdesk.local',
  fullName: 'Ravi Requester',
  role: 'Requester' as const,
};

function setup() {
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideRouter([
        { path: 'login', component: BlankPage },
        { path: 'set-password', component: BlankPage },
      ]),
    ],
  });

  return {
    auth: TestBed.inject(AuthService),
    http: TestBed.inject(HttpTestingController),
    router: TestBed.inject(Router),
  };
}

describe('AuthService', () => {
  beforeEach(() => sessionStorage.clear());
  afterEach(() => sessionStorage.clear());

  it('keeps the token and user in sessionStorage, and nowhere else, after login', () => {
    const { auth, http } = setup();

    auth.login({ email: ravi.email, password: 'secret' }).subscribe();
    http.expectOne('/api/auth/login').flush({ accessToken: 'jwt-token', expiresAtUtc: '2099-01-01T00:00:00Z', user: ravi });

    expect(sessionStorage.getItem(SESSION_STORAGE_KEY)).toContain('jwt-token');
    expect(localStorage.getItem(SESSION_STORAGE_KEY)).toBeNull();
    expect(auth.token).toBe('jwt-token');
    expect(auth.user()?.role).toBe('Requester');
  });

  it('removes the session on logout and goes to the login page', async () => {
    sessionStorage.setItem(
      SESSION_STORAGE_KEY,
      JSON.stringify({ accessToken: 'jwt-token', expiresAtUtc: '2099-01-01T00:00:00Z', user: ravi }),
    );
    const { auth, router } = setup();
    expect(auth.isAuthenticated()).toBe(true);

    auth.logout('expired');

    expect(sessionStorage.getItem(SESSION_STORAGE_KEY)).toBeNull();
    expect(auth.isAuthenticated()).toBe(false);
    await vi.waitFor(() => expect(router.url).toBe('/login?reason=expired'));
  });

  it('tells the server on a deliberate sign-out, with the token, and signs out here whatever it answers', async () => {
    sessionStorage.setItem(
      SESSION_STORAGE_KEY,
      JSON.stringify({ accessToken: 'jwt-token', expiresAtUtc: '2099-01-01T00:00:00Z', user: ravi }),
    );
    const { auth, http, router } = setup();

    auth.logout();

    const call = http.expectOne('/api/auth/logout');
    expect(call.request.method).toBe('POST');
    expect(call.request.headers.get('Authorization')).toBe('Bearer jwt-token');
    expect(auth.isAuthenticated()).toBe(false);
    expect(sessionStorage.getItem(SESSION_STORAGE_KEY)).toBeNull();
    call.flush({}, { status: 500, statusText: 'Server Error' });
    await vi.waitFor(() => expect(router.url).toBe('/login'));
  });

  it('does not call the server when the session ended because it expired', () => {
    sessionStorage.setItem(
      SESSION_STORAGE_KEY,
      JSON.stringify({ accessToken: 'jwt-token', expiresAtUtc: '2099-01-01T00:00:00Z', user: ravi }),
    );
    const { auth, http } = setup();

    auth.logout('expired');

    http.expectNone('/api/auth/logout');
  });

  it('does not call the server when nobody is signed in', () => {
    const { auth, http } = setup();

    auth.logout();

    http.expectNone('/api/auth/logout');
  });

  it('chooses a new password, keeps the fresh token the answer carries and drops the flag', () => {
    sessionStorage.setItem(
      SESSION_STORAGE_KEY,
      JSON.stringify({ accessToken: 'old-token', expiresAtUtc: '2099-01-01T00:00:00Z', user: { ...ravi, mustChangePassword: true } }),
    );
    const { auth, http } = setup();
    expect(auth.mustChangePassword()).toBe(true);

    let signedInAs: string | undefined;
    auth.changePassword({ currentPassword: 'First_Pass_1!', newPassword: 'Mine_Pass_2@' }).subscribe((user) => (signedInAs = user.email));

    const call = http.expectOne('/api/auth/change-password');
    expect(call.request.body).toEqual({ currentPassword: 'First_Pass_1!', newPassword: 'Mine_Pass_2@' });
    call.flush({ accessToken: 'new-token', expiresAtUtc: '2099-01-01T00:00:00Z', user: { ...ravi, mustChangePassword: false } });

    expect(signedInAs).toBe(ravi.email);
    expect(auth.token).toBe('new-token');
    expect(auth.mustChangePassword()).toBe(false);
    expect(sessionStorage.getItem(SESSION_STORAGE_KEY)).toContain('new-token');
  });

  it('keeps the old session when the password could not be changed', () => {
    sessionStorage.setItem(
      SESSION_STORAGE_KEY,
      JSON.stringify({ accessToken: 'old-token', expiresAtUtc: '2099-01-01T00:00:00Z', user: { ...ravi, mustChangePassword: true } }),
    );
    const { auth, http } = setup();

    auth.changePassword({ currentPassword: 'wrong', newPassword: 'Mine_Pass_2@' }).subscribe({ error: () => undefined });
    http.expectOne('/api/auth/change-password').flush({ status: 400 }, { status: 400, statusText: 'Bad Request' });

    expect(auth.token).toBe('old-token');
    expect(auth.mustChangePassword()).toBe(true);
  });

  it('asks for a reset link with the address only, and signs nobody in', () => {
    const { auth, http } = setup();
    let answered = false;

    auth.requestPasswordReset(ravi.email).subscribe(() => (answered = true));

    const call = http.expectOne('/api/auth/forgot-password');
    expect(call.request.method).toBe('POST');
    expect(call.request.body).toEqual({ email: ravi.email });
    call.flush(null, { status: 202, statusText: 'Accepted' });
    expect(answered).toBe(true);
    expect(auth.isAuthenticated()).toBe(false);
    expect(sessionStorage.getItem(SESSION_STORAGE_KEY)).toBeNull();
  });

  it('chooses a password with the token of a reset link, and signs nobody in', () => {
    const { auth, http } = setup();
    let answered = false;

    auth.resetPassword('the-token', 'Mine_Pass_2@').subscribe(() => (answered = true));

    const call = http.expectOne('/api/auth/reset-password');
    expect(call.request.method).toBe('POST');
    expect(call.request.body).toEqual({ token: 'the-token', newPassword: 'Mine_Pass_2@' });
    call.flush(null, { status: 204, statusText: 'No Content' });
    expect(answered).toBe(true);
    expect(auth.isAuthenticated()).toBe(false);
    expect(sessionStorage.getItem(SESSION_STORAGE_KEY)).toBeNull();
  });

  it('leaves a session that is open alone when a reset link is refused', () => {
    sessionStorage.setItem(
      SESSION_STORAGE_KEY,
      JSON.stringify({ accessToken: 'jwt-token', expiresAtUtc: '2099-01-01T00:00:00Z', user: ravi }),
    );
    const { auth, http } = setup();

    auth.resetPassword('used', 'Mine_Pass_2@').subscribe({ error: () => undefined });
    http.expectOne('/api/auth/reset-password').flush({ status: 400 }, { status: 400, statusText: 'Bad Request' });

    expect(auth.token).toBe('jwt-token');
  });

  it('remembers that the account must choose a password, and goes to that screen', async () => {
    sessionStorage.setItem(
      SESSION_STORAGE_KEY,
      JSON.stringify({ accessToken: 'jwt-token', expiresAtUtc: '2099-01-01T00:00:00Z', user: ravi }),
    );
    const { auth, router } = setup();
    expect(auth.mustChangePassword()).toBe(false);

    auth.requirePasswordChange();

    expect(auth.mustChangePassword()).toBe(true);
    expect(sessionStorage.getItem(SESSION_STORAGE_KEY)).toContain('"mustChangePassword":true');
    await vi.waitFor(() => expect(router.url).toBe('/set-password'));
  });

  it('ignores a stored session that has expired', () => {
    sessionStorage.setItem(
      SESSION_STORAGE_KEY,
      JSON.stringify({ accessToken: 'old-token', expiresAtUtc: '2000-01-01T00:00:00Z', user: ravi }),
    );

    const { auth } = setup();

    expect(auth.isAuthenticated()).toBe(false);
    expect(sessionStorage.getItem(SESSION_STORAGE_KEY)).toBeNull();
  });

  it('maps each role to its landing page', () => {
    const { auth } = setup();

    expect(auth.landingPath('Requester')).toBe('/my-requests');
    expect(auth.landingPath('Assignee')).toBe('/assigned');
    expect(auth.landingPath('Admin')).toBe('/dashboard');
  });
});