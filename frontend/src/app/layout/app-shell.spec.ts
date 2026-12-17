import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { AppShell } from './app-shell';
import { SESSION_STORAGE_KEY } from '../core/auth/auth.service';

async function render(): Promise<HTMLElement> {
  await TestBed.configureTestingModule({
    imports: [AppShell],
    providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
  }).compileComponents();

  const fixture = TestBed.createComponent(AppShell);
  fixture.detectChanges();
  await fixture.whenStable();
  return fixture.nativeElement as HTMLElement;
}

@Component({ template: '' })
class BlankPage {}

describe('AppShell', () => {
  beforeEach(() => sessionStorage.clear());
  afterEach(() => sessionStorage.clear());

  it('renders the toolbar title and no logout button when signed out', async () => {
    const element = await render();

    expect(element.querySelector('[data-testid="app-title-text"]')?.textContent).toContain(
      'HelpDesk',
    );
    expect(element.querySelector('[data-testid="app-logout-btn"]')).toBeNull();
  });

  it('shows the user name and a logout button when signed in', async () => {
    sessionStorage.setItem(
      SESSION_STORAGE_KEY,
      JSON.stringify({
        accessToken: 'jwt-token',
        expiresAtUtc: '2099-01-01T00:00:00Z',
        user: {
          id: 3,
          email: 'ravi@helpdesk.local',
          fullName: 'Ravi Requester',
          role: 'Requester',
        },
      }),
    );

    const element = await render();

    expect(element.querySelector('[data-testid="app-user-text"]')?.textContent).toContain(
      'Ravi Requester',
    );
    expect(element.querySelector('[data-testid="app-logout-btn"]')).not.toBeNull();
  });

  it('opens the dialog for changing the password from the top bar, and closes it again', async () => {
    sessionStorage.setItem(
      SESSION_STORAGE_KEY,
      JSON.stringify({
        accessToken: 'jwt-token',
        expiresAtUtc: '2099-01-01T00:00:00Z',
        user: { id: 3, email: 'ravi@helpdesk.local', fullName: 'Ravi Requester', role: 'Requester' },
      }),
    );
    const element = await render();
    expect(element.querySelector('[data-testid="change-password-dialog"]')).toBeNull();

    element.querySelector<HTMLElement>('[data-testid="app-change-password-btn"]')!.click();
    const fixtureElement = element;
    await Promise.resolve();
    TestBed.tick();

    expect(fixtureElement.querySelector('[data-testid="change-password-dialog"]')).not.toBeNull();

    fixtureElement.querySelector<HTMLElement>('[data-testid="change-password-close-btn"]')!.click();
    TestBed.tick();

    expect(fixtureElement.querySelector('[data-testid="change-password-dialog"]')).toBeNull();
  });

  it('has no button for changing the password when signed out', async () => {
    const element = await render();

    expect(element.querySelector('[data-testid="app-change-password-btn"]')).toBeNull();
  });

  it('shows Pending Approvals with the count for someone who approves', async () => {
    sessionStorage.setItem(
      SESSION_STORAGE_KEY,
      JSON.stringify({
        accessToken: 'jwt-token',
        expiresAtUtc: '2099-01-01T00:00:00Z',
        user: {
          id: 3,
          email: 'meera@helpdesk.local',
          fullName: 'Meera Manager',
          role: 'Requester',
        },
      }),
    );
    const element = await render();
    const http = TestBed.inject(HttpTestingController);

    http
      .match((req) => req.url.endsWith('/api/approvals/summary'))
      .forEach((req) =>
        req.flush({ canApprove: true, pendingCount: 3, reminderAfterWorkingDays: 2 }),
      );
    await Promise.resolve();
    TestBed.tick();

    expect(element.querySelector('[data-testid="nav-pending-approvals-link"]')).not.toBeNull();
    expect(
      element.querySelector('[data-testid="nav-pending-approvals-link-count"]')?.textContent,
    ).toContain('3');
  });

  it('hides Pending Approvals from someone who approves nothing', async () => {
    sessionStorage.setItem(
      SESSION_STORAGE_KEY,
      JSON.stringify({
        accessToken: 'jwt-token',
        expiresAtUtc: '2099-01-01T00:00:00Z',
        user: {
          id: 3,
          email: 'ravi@helpdesk.local',
          fullName: 'Ravi Requester',
          role: 'Requester',
        },
      }),
    );
    const element = await render();
    const http = TestBed.inject(HttpTestingController);

    http
      .match((req) => req.url.endsWith('/api/approvals/summary'))
      .forEach((req) =>
        req.flush({ canApprove: false, pendingCount: 0, reminderAfterWorkingDays: 2 }),
      );
    await Promise.resolve();
    TestBed.tick();

    expect(element.querySelector('[data-testid="nav-pending-approvals-link"]')).toBeNull();
  });

  it('keeps the System link highlighted on both System Management tabs, and only there', async () => {
    sessionStorage.setItem(
      SESSION_STORAGE_KEY,
      JSON.stringify({
        accessToken: 'jwt-token',
        expiresAtUtc: '2099-01-01T00:00:00Z',
        user: { id: 1, email: 'admin@helpdesk.local', fullName: 'Asha Admin', role: 'Admin' },
      }),
    );
    await TestBed.configureTestingModule({
      imports: [AppShell],
      providers: [
        provideRouter([
          { path: 'admin/users', component: BlankPage },
          { path: 'admin/sub-categories', component: BlankPage },
          { path: 'dashboard', component: BlankPage },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    }).compileComponents();
    const router = TestBed.inject(Router);
    const fixture = TestBed.createComponent(AppShell);
    const element = fixture.nativeElement as HTMLElement;
    const system = () => element.querySelector('[data-testid="nav-users-link"]')!;

    await router.navigateByUrl('/admin/sub-categories');
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(system().getAttribute('aria-current')).toBe('page');
    expect(system().classList).toContain('text-primary');

    await router.navigateByUrl('/admin/users');
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(system().getAttribute('aria-current')).toBe('page');

    await router.navigateByUrl('/dashboard');
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(system().getAttribute('aria-current')).toBeNull();
    expect(system().classList).not.toContain('text-primary');
  });
});
