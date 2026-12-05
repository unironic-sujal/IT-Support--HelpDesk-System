import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { describe, expect, it } from 'vitest';
import { HealthService } from '../core/api/health.service';
import { StatusPage } from './status-page';

describe('StatusPage', () => {
  it('shows the API status, build number and seeded sub-category count', async () => {
    const service = {
      getHealth: () =>
        of({
          status: 'Healthy',
          buildNumber: '42',
          checkedAtUtc: '2026-12-01T09:30:00Z',
          totalDurationMs: 5,
          checks: [{ name: 'database', status: 'Healthy', durationMs: 4 }],
        }),
      getSystemInfo: () =>
        of({
          name: 'HelpDesk IT Support API',
          buildNumber: '42',
          environment: 'Testing',
          utcNow: '2026-12-01T09:30:00Z',
          subCategoryCount: 9,
        }),
    };
    await TestBed.configureTestingModule({
      imports: [StatusPage],
      providers: [{ provide: HealthService, useValue: service }],
    }).compileComponents();

    const fixture = TestBed.createComponent(StatusPage);
    fixture.detectChanges();
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('[data-testid="status-api-badge"]')?.textContent).toContain('Healthy');
    expect(element.querySelector('[data-testid="status-build-text"]')?.textContent).toContain('42');
    expect(element.querySelector('[data-testid="status-info-text"]')?.textContent).toContain('9 sub-categories');
  });
});