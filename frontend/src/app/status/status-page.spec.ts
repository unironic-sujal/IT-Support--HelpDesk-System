import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { HealthService } from '../core/api/health.service';
import { AuthService } from '../core/auth/auth.service';
import { StatusPage } from './status-page';

async function open(role: string | null, mustChangePassword = false) {
  const service = {
    getHealth: () => of({ status: 'Healthy', checkedAtUtc: '2026-12-01T09:30:00Z' }),
    getSystemInfo: vi.fn(() =>
      of({
        name: 'HelpDesk IT Support API',
        buildNumber: '42',
        environment: 'Testing',
        utcNow: '2026-12-01T09:30:00Z',
        subCategoryCount: 9,
      }),
    ),
  };
  await TestBed.configureTestingModule({
    imports: [StatusPage],
    providers: [
      { provide: HealthService, useValue: service },
      { provide: AuthService, useValue: { user: signal(role ? { role } : null), mustChangePassword: signal(mustChangePassword) } },
    ],
  }).compileComponents();

  const fixture = TestBed.createComponent(StatusPage);
  fixture.detectChanges();
  await fixture.whenStable();
  return { service, element: fixture.nativeElement as HTMLElement };
}

describe('StatusPage', () => {
  it('shows an Admin the API status, the build number and the seeded sub-category count', async () => {
    const { element } = await open('Admin');

    expect(element.querySelector('[data-testid="status-api-badge"]')?.textContent).toContain('Healthy');
    expect(element.querySelector('[data-testid="status-build-text"]')?.textContent).toContain('42');
    expect(element.querySelector('[data-testid="status-info-text"]')?.textContent).toContain('9 sub-categories');
  });

  it.each([
    ['nobody signed in', null, false],
    ['a Requester', 'Requester', false],
    ['an Admin who still has to choose a password', 'Admin', true],
  ])('tells %s only whether the API works', async (_who, role, mustChangePassword) => {
    const { service, element } = await open(role, mustChangePassword);

    expect(element.querySelector('[data-testid="status-api-badge"]')?.textContent).toContain('Healthy');
    expect(element.querySelector('[data-testid="status-build-text"]')).toBeNull();
    expect(element.querySelector('[data-testid="status-info-text"]')).toBeNull();
    expect(service.getSystemInfo).not.toHaveBeenCalled();
  });
});
