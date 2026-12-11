import { TestBed } from '@angular/core/testing';
import {
  ActivatedRouteSnapshot,
  CanActivateFn,
  Router,
  RouterStateSnapshot,
  UrlTree,
  provideRouter,
} from '@angular/router';
import { describe, expect, it } from 'vitest';
import { authGuard, guestGuard, roleGuard } from './auth.guards';
import { AuthUser } from './auth.models';
import { AuthService } from './auth.service';

const requester: AuthUser = { id: 3, email: 'ravi@helpdesk.local', fullName: 'Ravi', role: 'Requester' };

function outcome(guard: CanActivateFn, user: AuthUser | null, wanted?: { url?: string; returnUrl?: string }): boolean | string {
  TestBed.resetTestingModule();
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      {
        provide: AuthService,
        useValue: {
          user: () => user,
          isAuthenticated: () => user !== null,
          landingPath: (role: string) => (role === 'Requester' ? '/my-requests' : '/assigned'),
        },
      },
    ],
  });

  const router = TestBed.inject(Router);
  const result = TestBed.runInInjectionContext(() =>
    guard(
      { queryParamMap: { get: () => wanted?.returnUrl ?? null } } as unknown as ActivatedRouteSnapshot,
      { url: wanted?.url } as RouterStateSnapshot,
    ),
  ) as boolean | UrlTree;

  return result instanceof UrlTree ? router.serializeUrl(result) : result;
}

describe('route guards', () => {
  it('remembers the page a signed-out visitor wanted, so sign in can go back to it', () => {
    expect(outcome(authGuard, null, { url: '/requests/12' })).toBe('/login?returnUrl=%2Frequests%2F12');
    expect(outcome(roleGuard('Requester'), null, { url: '/requests/12?tab=history' })).toBe('/login?returnUrl=%2Frequests%2F12%3Ftab%3Dhistory');
  });

  it('does not remember an address that is not a page of this app', () => {
    expect(outcome(authGuard, null, { url: '//evil.example' })).toBe('/login');
  });

  it('sends a signed-in user who opens the login page to the page they wanted', () => {
    expect(outcome(guestGuard, requester, { returnUrl: '/requests/12' })).toBe('/requests/12');
    expect(outcome(guestGuard, requester, { returnUrl: 'https://evil.example' })).toBe('/my-requests');
  });

  it('sends a signed-out visitor to the login page', () => {
    expect(outcome(authGuard, null)).toBe('/login');
  });

  it('lets a signed-in user through', () => {
    expect(outcome(authGuard, requester)).toBe(true);
  });

  it('lets a role through to its own page', () => {
    expect(outcome(roleGuard('Requester'), requester)).toBe(true);
  });

  it('sends a user who opens another role\'s page to their own landing page', () => {
    expect(outcome(roleGuard('Admin'), requester)).toBe('/my-requests');
  });

  it('sends a signed-out visitor from a role page to the login page', () => {
    expect(outcome(roleGuard('Admin'), null)).toBe('/login');
  });

  it('sends a signed-in user away from the login page', () => {
    expect(outcome(guestGuard, requester)).toBe('/my-requests');
  });
});