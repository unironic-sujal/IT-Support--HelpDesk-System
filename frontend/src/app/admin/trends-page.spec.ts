import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Observable, of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { AiService } from '../core/api/ai.service';
import { AiUsage, Dashboard, VolumeQuery, VolumeReport } from '../core/api/reports.models';
import { ReportsService } from '../core/api/reports.service';
import { TrendsPage } from './trends-page';

const usage = (over: Partial<AiUsage> = {}): AiUsage => ({
  windowDays: 30,
  intakeEnabled: true,
  intakeDrafts: 8,
  intakeUsed: 5,
  suggestionsEnabled: true,
  suggestions: 1,
  suggestionsUsed: 1,
  workbenchEnabled: true,
  prioritySuggestions: 3,
  prioritySuggestionsUsed: 2,
  catchUps: 4,
  replyDrafts: 3,
  replyDraftsUsed: 1,
  digestEnabled: true,
  digests: 2,
  ...over,
});

const volume = (): VolumeReport => ({
  from: '2026-11-13',
  to: '2026-12-12',
  granularity: 'Day',
  created: 14,
  resolved: 11,
  completionPercent: 79,
  averageResolveMinutes: 200,
  slaMetPercent: 91,
  satisfactionAverage: 4.5,
  satisfactionCount: 2,
  previous: {
    from: '2026-10-14',
    to: '2026-11-12',
    created: 10,
    resolved: 9,
    completionPercent: 90,
    averageResolveMinutes: 240,
    slaMetPercent: 88,
    satisfactionAverage: 4,
    satisfactionCount: 3,
  },
  points: [
    { periodStart: '2026-12-10', created: 3, resolved: 1 },
    { periodStart: '2026-12-11', created: 0, resolved: 2 },
  ],
  bySubCategory: [
    {
      subCategoryId: 1,
      name: 'Hardware',
      created: 14,
      resolvedOfCreated: 11,
      completionPercent: 79,
      averageResolveMinutes: 200,
    },
  ],
});

async function render(
  options: { aiUsage?: AiUsage | null; dashboardError?: boolean; volumeError?: boolean } = {},
) {
  const dashboardCall = vi.fn((): Observable<Dashboard> =>
    options.dashboardError
      ? throwError(() => new HttpErrorResponse({ status: 500 }))
      : of({ aiUsage: options.aiUsage === undefined ? usage() : options.aiUsage } as Dashboard),
  );
  const volumes = vi.fn<(query: VolumeQuery) => unknown>(() =>
    options.volumeError ? throwError(() => new HttpErrorResponse({ status: 500 })) : of(volume()),
  );
  await TestBed.configureTestingModule({
    imports: [TrendsPage],
    providers: [
      provideRouter([]),
      { provide: AiService, useValue: { digest: vi.fn() } },
      { provide: ReportsService, useValue: { dashboard: dashboardCall, volumes } },
    ],
  }).compileComponents();

  const fixture = TestBed.createComponent(TrendsPage);
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
  return { fixture, element: fixture.nativeElement as HTMLElement, dashboardCall, volumes };
}

const one = (element: HTMLElement, id: string) =>
  element.querySelector<HTMLElement>(`[data-testid="${id}"]`);
const text = (element: HTMLElement, id: string) =>
  one(element, id)?.textContent?.replace(/\s+/g, ' ').trim();

describe('TrendsPage', () => {
  it('shows the trends under the dashboard header, with the Trends tab and the way back to Right now', async () => {
    const { element } = await render();

    expect(text(element, 'dashboard-title-text')).toBe('Operations Dashboard');
    expect(one(element, 'dashboard-tab-live-link')?.getAttribute('href')).toBe('/dashboard');
    expect(one(element, 'dashboard-tab-trends-link')?.getAttribute('href')).toBe(
      '/dashboard/trends',
    );
    expect(one(element, 'dashboard-trends')).not.toBeNull();
    expect(one(element, 'dashboard-trend-tiles')).not.toBeNull();
    // The queue is the other tab.
    expect(one(element, 'dashboard-open-card')).toBeNull();
    expect(one(element, 'dashboard-live')).toBeNull();
  });

  it('shows how much the AI help was used, only for the features that are on, and nothing when all are off', async () => {
    const both = await render();
    expect(text(both.element, 'dashboard-ai-usage-text')).toBe(
      'AI help (30d): 8 chat drafts, 5 raised · 1 suggestion, 1 followed · 3 priority suggestions, 2 followed · 4 catch-ups · 3 reply drafts, 1 posted · 2 digests',
    );
    TestBed.resetTestingModule();

    const chatOnly = await render({
      aiUsage: usage({
        intakeDrafts: 1,
        intakeUsed: 0,
        suggestionsEnabled: false,
        workbenchEnabled: false,
        digestEnabled: false,
      }),
    });
    expect(text(chatOnly.element, 'dashboard-ai-usage-text')).toBe(
      'AI help (30d): 1 chat draft, 0 raised',
    );
    TestBed.resetTestingModule();

    const off = await render({ aiUsage: null });
    expect(one(off.element, 'dashboard-ai-usage-text')).toBeNull();
  });

  it('shows the digest card only while the digest is switched on', async () => {
    const on = await render();
    expect(one(on.element, 'digest-card')).not.toBeNull();
    TestBed.resetTestingModule();

    const off = await render({ aiUsage: usage({ digestEnabled: false }) });
    expect(one(off.element, 'digest-card')).toBeNull();
    TestBed.resetTestingModule();

    const none = await render({ aiUsage: null });
    expect(one(none.element, 'digest-card')).toBeNull();
  });

  it('keeps the trends, and leaves the AI help out, when the dashboard figures cannot be loaded', async () => {
    const { element } = await render({ dashboardError: true });

    expect(one(element, 'dashboard-trend-tiles')).not.toBeNull();
    expect(one(element, 'dashboard-ai-usage-text')).toBeNull();
    expect(one(element, 'digest-card')).toBeNull();
  });

  it('keeps the AI help when only the trends fail', async () => {
    const { element } = await render({ volumeError: true });

    expect(one(element, 'dashboard-trend-error')).not.toBeNull();
    expect(one(element, 'digest-card')).not.toBeNull();
    expect(one(element, 'dashboard-ai-usage-text')).not.toBeNull();
  });

  it('asks again for the trends and for the AI figures when Refresh is pressed', async () => {
    const { fixture, element, dashboardCall, volumes } = await render();
    expect(dashboardCall).toHaveBeenCalledTimes(1);
    expect(volumes).toHaveBeenCalledTimes(1);

    one(element, 'dashboard-refresh-btn')!.click();
    fixture.detectChanges();
    await fixture.whenStable();

    expect(dashboardCall).toHaveBeenCalledTimes(2);
    expect(volumes).toHaveBeenCalledTimes(2);
  });
});
