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
import { authGuard, guestGuard, landingGuard, passwordChangeGuard, roleGuard } from './auth.guards';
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
          mustChangePassword: () => user?.mustChangePassword === true,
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

const mustChoose: AuthUser = { ...requester, mustChangePassword: true };

describe('route guards', () => {
  it('sends a person who has to choose a password to that screen from every page, remembering the page', () => {
    expect(outcome(authGuard, mustChoose, { url: '/requests/12' })).toBe('/set-password?returnUrl=%2Frequests%2F12');
    expect(outcome(authGuard, mustChoose)).toBe('/set-password');
    expect(outcome(roleGuard('Requester'), mustChoose, { url: '/my-requests' })).toBe('/set-password?returnUrl=%2Fmy-requests');
    expect(outcome(guestGuard, mustChoose, { returnUrl: '/requests/12' })).toBe('/set-password?returnUrl=%2Frequests%2F12');
    expect(outcome(landingGuard, mustChoose)).toBe('/set-password');
  });

  it('never remembers the screen for choosing a password as the page to come back to', () => {
    expect(outcome(authGuard, mustChoose, { url: '/set-password' })).toBe('/set-password');
  });

  it('sends everybody else from the root to their landing page, and a signed-out visitor to the login page', () => {
    expect(outcome(landingGuard, requester)).toBe('/my-requests');
    expect(outcome(landingGuard, null)).toBe('/login');
  });

  it('opens the screen for choosing a password only to a person who has to choose one', () => {
    expect(outcome(passwordChangeGuard, mustChoose)).toBe(true);
    expect(outcome(passwordChangeGuard, requester)).toBe('/my-requests');
    expect(outcome(passwordChangeGuard, requester, { returnUrl: '/requests/12' })).toBe('/requests/12');
    expect(outcome(passwordChangeGuard, null)).toBe('/login');
  });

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