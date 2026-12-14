import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Subject, of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { VolumeQuery, VolumeReport } from '../../core/api/reports.models';
import { ReportsService } from '../../core/api/reports.service';
import { addDays } from './chart-math';
import { TrendsPanel } from './trends-panel';

const report = (over: Partial<VolumeReport> = {}): VolumeReport => ({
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
      subCategoryId: 2,
      name: 'Software',
      created: 4,
      resolvedOfCreated: 4,
      completionPercent: 100,
      averageResolveMinutes: null,
    },
    {
      subCategoryId: 1,
      name: 'Hardware',
      created: 10,
      resolvedOfCreated: 7,
      completionPercent: 70,
      averageResolveMinutes: 200,
    },
  ],
  ...over,
});

async function render(
  options: { report?: VolumeReport; fail?: boolean; stream?: Subject<VolumeReport> } = {},
) {
  const volumes = vi.fn<(query: VolumeQuery) => unknown>(() =>
    options.fail
      ? throwError(() => new HttpErrorResponse({ status: 500 }))
      : (options.stream ?? of(options.report ?? report())),
  );
  await TestBed.configureTestingModule({
    imports: [TrendsPanel],
    providers: [provideRouter([]), { provide: ReportsService, useValue: { volumes } }],
  }).compileComponents();

  const fixture = TestBed.createComponent(TrendsPanel);
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
  return { fixture, element: fixture.nativeElement as HTMLElement, volumes };
}

const one = (element: HTMLElement, id: string) =>
  element.querySelector<HTMLElement>(`[data-testid="${id}"]`);
const all = (element: HTMLElement, id: string) =>
  Array.from(element.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`));
const text = (element: HTMLElement, id: string) =>
  one(element, id)?.textContent?.replace(/\s+/g, ' ').trim();

const click = (fixture: { detectChanges(): void }, element: HTMLElement, id: string) => {
  one(element, id)!.click();
  fixture.detectChanges();
};

const change = (
  fixture: { detectChanges(): void },
  element: HTMLElement,
  id: string,
  value: string,
) => {
  const input = one(element, id) as HTMLInputElement;
  input.value = value;
  input.dispatchEvent(new Event('change'));
  fixture.detectChanges();
};

describe('TrendsPanel', () => {
  it('opens on the last 30 days, which the server works out, in days', async () => {
    const { element, volumes } = await render();

    expect(volumes).toHaveBeenCalledWith({ from: null, to: null, granularity: 'Day' });
    expect(one(element, 'dashboard-range-30-btn')?.getAttribute('aria-pressed')).toBe('true');
    expect(one(element, 'dashboard-range-7-btn')?.getAttribute('aria-pressed')).toBe('false');
    expect(one(element, 'dashboard-group-day-btn')?.getAttribute('aria-pressed')).toBe('true');
    expect(text(element, 'dashboard-range-text')).toBe(
      '13 Nov – 12 Dec 2026, compared with 14 Oct – 12 Nov 2026',
    );
  });

  it('sets each headline figure beside the stretch before it, and says which way is good news', async () => {
    const { element } = await render();

    expect(text(element, 'dashboard-trend-created-value-text')).toBe('14');
    expect(text(element, 'dashboard-trend-created-delta-text')).toContain(
      '+40% vs the previous 30 days',
    );
    expect(
      element.querySelector(
        '[data-testid="dashboard-trend-created-delta-text"] .text-success, [data-testid="dashboard-trend-created-delta-text"] .text-error',
      ),
    ).toBeNull();

    expect(text(element, 'dashboard-trend-resolved-value-text')).toBe('11');
    expect(text(element, 'dashboard-trend-resolved-delta-text')).toContain('+22%');
    expect(text(element, 'dashboard-trend-resolved-caption-text')).toBe(
      '79% of what was raised is resolved',
    );

    expect(text(element, 'dashboard-trend-sla-value-text')).toBe('91%');
    expect(text(element, 'dashboard-trend-sla-delta-text')).toContain('+3 pts');
    expect(text(element, 'dashboard-trend-sla-caption-text')).toBe(
      'of 11 resolved requests met their target',
    );

    expect(text(element, 'dashboard-trend-resolve-time-value-text')).toBe('3h 20m');
    expect(text(element, 'dashboard-trend-resolve-time-delta-text')).toContain('−17%');
    expect(
      element.querySelector(
        '[data-testid="dashboard-trend-resolve-time-delta-text"] .text-success',
      ),
    ).not.toBeNull();

    expect(text(element, 'dashboard-trend-satisfaction-value-text')).toBe('4.5 / 5');
    expect(text(element, 'dashboard-trend-satisfaction-delta-text')).toContain('+0.5');
    expect(text(element, 'dashboard-trend-satisfaction-caption-text')).toBe(
      '2 ratings from Requesters',
    );
  });

  it('shows sparklines only for what was raised and what was resolved', async () => {
    const { element } = await render();

    expect(
      element.querySelectorAll('[data-testid="dashboard-trend-created-tile"] app-sparkline'),
    ).toHaveLength(1);
    expect(
      element.querySelectorAll('[data-testid="dashboard-trend-resolved-tile"] app-sparkline'),
    ).toHaveLength(1);
    expect(
      element.querySelectorAll('[data-testid="dashboard-trend-sla-tile"] app-sparkline'),
    ).toHaveLength(0);
  });

  it('colours a slower resolve time as bad news and a lower satisfaction too', async () => {
    const { element } = await render({
      report: report({
        averageResolveMinutes: 300,
        satisfactionAverage: 3.5,
      }),
    });

    expect(
      element.querySelector('[data-testid="dashboard-trend-resolve-time-delta-text"] .text-error'),
    ).not.toBeNull();
    expect(
      element.querySelector('[data-testid="dashboard-trend-satisfaction-delta-text"] .text-error'),
    ).not.toBeNull();
  });

  it('says plainly when there is nothing to show or compare with', async () => {
    const { element } = await render({
      report: report({
        slaMetPercent: null,
        satisfactionAverage: null,
        satisfactionCount: 0,
        averageResolveMinutes: null,
        previous: {
          ...report().previous,
          created: 0,
          resolved: 0,
          slaMetPercent: null,
          averageResolveMinutes: null,
          satisfactionAverage: null,
          satisfactionCount: 0,
        },
      }),
    });

    expect(text(element, 'dashboard-trend-sla-value-text')).toBe('—');
    expect(text(element, 'dashboard-trend-resolve-time-value-text')).toBe('n/a');
    expect(text(element, 'dashboard-trend-satisfaction-value-text')).toBe('—');
    expect(text(element, 'dashboard-trend-satisfaction-caption-text')).toBe(
      'No ratings in the range',
    );
    expect(text(element, 'dashboard-trend-created-delta-text')).toBe('Nothing to compare with yet');
  });

  it('shows the chart with the summary of the range and a row per sub-category, the busiest first', async () => {
    const { element } = await render();

    expect(text(element, 'dashboard-trend-summary-text')).toBe(
      '14 created · 11 resolved · 79% completion rate',
    );
    expect(all(element, 'dashboard-trend-point')).toHaveLength(2);
    const rows = all(element, 'dashboard-subcategory-row');
    expect(rows.map((row) => row.querySelector('a')?.textContent?.trim())).toEqual([
      'Hardware',
      'Software',
    ]);
    expect(text(rows[0], 'dashboard-subcategory-count-text')).toBe(
      '10 created · 7 resolved (70%) · avg 3h 20m',
    );
    expect(text(rows[1], 'dashboard-subcategory-count-text')).toBe('4 created · 4 resolved (100%)');
    expect(rows[0].querySelector('a')?.getAttribute('href')).toBe(
      '/admin/requests?subCategoryId=1',
    );
  });

  it('draws each sub-category as long as what was raised and filled as far as it is resolved', async () => {
    const { element } = await render();

    const rows = all(element, 'dashboard-subcategory-row');
    const track = (row: HTMLElement) => row.querySelector<HTMLElement>('span.rounded-full')!;
    expect(track(rows[0]).style.width).toBe('100%');
    expect(track(rows[0]).querySelector<HTMLElement>('span')!.style.width).toBe('70%');
    expect(track(rows[1]).style.width).toBe('40%');
    expect(track(rows[1]).querySelector<HTMLElement>('span')!.style.width).toBe('100%');
  });

  it('asks for the last 7 or 90 days ending today, and for the server’s 30 days again', async () => {
    const { fixture, element, volumes } = await render();
    const today = new Date().toISOString().slice(0, 10);

    click(fixture, element, 'dashboard-range-7-btn');
    expect(volumes).toHaveBeenLastCalledWith({
      from: addDays(today, -6),
      to: today,
      granularity: 'Day',
    });
    expect(one(element, 'dashboard-range-7-btn')?.getAttribute('aria-pressed')).toBe('true');
    expect(one(element, 'dashboard-range-30-btn')?.getAttribute('aria-pressed')).toBe('false');

    click(fixture, element, 'dashboard-range-90-btn');
    expect(volumes).toHaveBeenLastCalledWith({
      from: addDays(today, -89),
      to: today,
      granularity: 'Day',
    });

    click(fixture, element, 'dashboard-range-30-btn');
    expect(volumes).toHaveBeenLastCalledWith({ from: null, to: null, granularity: 'Day' });
  });

  it('does not ask again for the range that is already chosen', async () => {
    const { fixture, element, volumes } = await render();
    const calls = volumes.mock.calls.length;

    click(fixture, element, 'dashboard-range-30-btn');
    click(fixture, element, 'dashboard-group-day-btn');

    expect(volumes.mock.calls.length).toBe(calls);
  });

  it('groups by week without changing the range', async () => {
    const { fixture, element, volumes } = await render();

    click(fixture, element, 'dashboard-group-week-btn');

    expect(volumes).toHaveBeenLastCalledWith({ from: null, to: null, granularity: 'Week' });
    expect(one(element, 'dashboard-group-week-btn')?.getAttribute('aria-pressed')).toBe('true');
  });

  it('takes two dates, starting from the range on the screen, and asks only once both make a range', async () => {
    const { fixture, element, volumes } = await render();
    const calls = volumes.mock.calls.length;

    click(fixture, element, 'dashboard-range-custom-btn');
    expect((one(element, 'dashboard-range-from-input') as HTMLInputElement).value).toBe(
      '2026-11-13',
    );
    expect((one(element, 'dashboard-range-to-input') as HTMLInputElement).value).toBe('2026-12-12');
    expect(volumes.mock.calls.length).toBe(calls);

    change(fixture, element, 'dashboard-range-from-input', '2026-12-01');
    expect(volumes).toHaveBeenLastCalledWith({
      from: '2026-12-01',
      to: '2026-12-12',
      granularity: 'Day',
    });
    expect(one(element, 'dashboard-range-custom-btn')?.getAttribute('aria-pressed')).toBe('true');

    change(fixture, element, 'dashboard-range-to-input', '2026-12-05');
    expect(volumes).toHaveBeenLastCalledWith({
      from: '2026-12-01',
      to: '2026-12-05',
      granularity: 'Day',
    });
  });

  it('keeps the chosen dates when the grouping changes', async () => {
    const { fixture, element, volumes } = await render();
    click(fixture, element, 'dashboard-range-custom-btn');
    change(fixture, element, 'dashboard-range-from-input', '2026-12-01');

    click(fixture, element, 'dashboard-group-week-btn');

    expect(volumes).toHaveBeenLastCalledWith({
      from: '2026-12-01',
      to: '2026-12-12',
      granularity: 'Week',
    });
  });

  it('refuses a range that ends before it starts, or lacks a date, without asking the server', async () => {
    const { fixture, element, volumes } = await render();
    click(fixture, element, 'dashboard-range-custom-btn');
    const calls = volumes.mock.calls.length;

    change(fixture, element, 'dashboard-range-from-input', '2026-12-20');
    expect(text(element, 'dashboard-range-error-text')).toBe(
      'Choose a start date that is not after the end date.',
    );

    change(fixture, element, 'dashboard-range-from-input', '');
    expect(one(element, 'dashboard-range-error-text')).not.toBeNull();
    expect(volumes.mock.calls.length).toBe(calls);

    change(fixture, element, 'dashboard-range-from-input', '2026-12-02');
    expect(one(element, 'dashboard-range-error-text')).toBeNull();
    expect(volumes.mock.calls.length).toBe(calls + 1);
  });

  it('clears a refused range when a preset is chosen', async () => {
    const { fixture, element } = await render();
    click(fixture, element, 'dashboard-range-custom-btn');
    change(fixture, element, 'dashboard-range-from-input', '2026-12-20');

    click(fixture, element, 'dashboard-range-7-btn');

    expect(one(element, 'dashboard-range-error-text')).toBeNull();
    expect(one(element, 'dashboard-range-from-input')).toBeNull();
  });

  it('shows an empty state, and still the figures, when nothing happened in the range', async () => {
    const { element } = await render({
      report: report({
        created: 0,
        resolved: 0,
        completionPercent: null,
        averageResolveMinutes: null,
        slaMetPercent: null,
        points: [],
        bySubCategory: [],
      }),
    });

    expect(one(element, 'dashboard-trend-empty')?.textContent).toContain(
      'No requests in this range',
    );
    expect(one(element, 'dashboard-trend-empty')?.textContent).toContain(
      '13 Nov 2026 and 12 Dec 2026',
    );
    expect(text(element, 'dashboard-trend-created-value-text')).toBe('0');
    expect(one(element, 'dashboard-trend-chart')).toBeNull();
    expect(all(element, 'dashboard-subcategory-row')).toHaveLength(0);
  });

  it('shows an error with a retry, and shows the trends once the retry works', async () => {
    const { fixture, element, volumes } = await render({ fail: true });
    expect(one(element, 'dashboard-trend-error')).not.toBeNull();
    expect(one(element, 'dashboard-trend-tiles')).toBeNull();

    volumes.mockImplementation(() => of(report()));
    one(element, 'error-state-retry-btn')!.click();
    fixture.detectChanges();

    expect(one(element, 'dashboard-trend-error')).toBeNull();
    expect(text(element, 'dashboard-trend-created-value-text')).toBe('14');
  });

  it('keeps what is on the screen, dimmed, while a new range loads', async () => {
    const stream = new Subject<VolumeReport>();
    const first = await render();
    first.volumes.mockImplementation(() => stream);

    click(first.fixture, first.element, 'dashboard-range-7-btn');

    expect(text(first.element, 'dashboard-trend-created-value-text')).toBe('14');
    expect(
      one(first.element, 'dashboard-trend-tiles')?.parentElement?.classList.contains('opacity-60'),
    ).toBe(true);
    expect(one(first.element, 'dashboard-trend-loading')).toBeNull();

    stream.next(report({ created: 5 }));
    stream.complete();
    first.fixture.detectChanges();
    expect(text(first.element, 'dashboard-trend-created-value-text')).toBe('5');
    expect(
      one(first.element, 'dashboard-trend-tiles')?.parentElement?.classList.contains('opacity-60'),
    ).toBe(false);
  });

  it('shows placeholders, not an empty page, while the first report loads', async () => {
    const { element } = await render({ stream: new Subject<VolumeReport>() });

    expect(one(element, 'dashboard-trend-loading')).not.toBeNull();
  });

  it('asks again for the range on the screen when told to reload', async () => {
    const { fixture, volumes } = await render();
    click(fixture, fixture.nativeElement, 'dashboard-range-7-btn');
    const calls = volumes.mock.calls.length;

    fixture.componentInstance.reload();

    expect(volumes.mock.calls.length).toBe(calls + 1);
    expect(volumes.mock.calls[calls][0]).toEqual(volumes.mock.calls[calls - 1][0]);
  });
});
