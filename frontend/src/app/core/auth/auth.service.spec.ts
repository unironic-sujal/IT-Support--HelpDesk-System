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
      provideRouter([{ path: 'login', component: BlankPage }]),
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