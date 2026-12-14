import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { ReportGranularity, VolumePoint } from '../../core/api/reports.models';
import { TrendChart } from './trend-chart';

const points: VolumePoint[] = [
  { periodStart: '2026-12-08', created: 2, resolved: 0 },
  { periodStart: '2026-12-09', created: 5, resolved: 3 },
  { periodStart: '2026-12-10', created: 1, resolved: 4 },
];

async function render(data: VolumePoint[] = points, granularity: ReportGranularity = 'Day') {
  await TestBed.configureTestingModule({ imports: [TrendChart] }).compileComponents();
  const fixture = TestBed.createComponent(TrendChart);
  fixture.componentRef.setInput('points', data);
  fixture.componentRef.setInput('granularity', granularity);
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  return { fixture, element };
}

const one = (element: HTMLElement, id: string) =>
  element.querySelector<HTMLElement>(`[data-testid="${id}"]`);
const all = (element: HTMLElement, id: string) =>
  Array.from(element.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`));
const text = (element: HTMLElement, id: string) =>
  one(element, id)?.textContent?.replace(/\s+/g, ' ').trim();

/** The pointer at a distance from the left edge of the picture; in the test the picture is 720 wide and starts at 0. */
function pointAt(fixture: { detectChanges(): void }, element: HTMLElement, clientX: number) {
  element
    .querySelector('svg')!
    .dispatchEvent(new MouseEvent('pointermove', { clientX, bubbles: true }));
  fixture.detectChanges();
}

describe('TrendChart', () => {
  it('is a picture with a name that says what it shows, a legend and a hit area per period', async () => {
    const { element } = await render();

    const svg = element.querySelector('svg')!;
    expect(svg.getAttribute('role')).toBe('img');
    expect(svg.getAttribute('aria-label')).toBe(
      'Requests created and resolved per day from 8 Dec to 10 Dec: 8 created and 7 resolved. The table view lists every day.',
    );
    expect(
      Array.from(element.querySelectorAll('[data-testid="dashboard-trend-legend"] li')).map(
        (item) => item.textContent?.trim(),
      ),
    ).toEqual(['Created', 'Resolved']);
    expect(all(element, 'dashboard-trend-point')).toHaveLength(3);
  });

  it('draws both lines, a wash under the created one and the axis from nothing to a round top', async () => {
    const { element } = await render();

    const paths = Array.from(element.querySelectorAll('svg path'));
    expect(paths).toHaveLength(3);
    expect(paths[0].getAttribute('class')).toBe('fill-chart-1/10');
    expect(paths[1].getAttribute('class')).toBe('stroke-chart-1');
    expect(paths[2].getAttribute('class')).toBe('stroke-chart-2');
    expect(
      Array.from(element.querySelectorAll('svg text.tabular-nums:not([data-testid])')).map((item) =>
        item.textContent?.trim(),
      ),
    ).toEqual(['0', '1', '2', '3', '4', '5']);
  });

  it('names the busiest period on the chart', async () => {
    const { element } = await render();

    expect(text(element, 'dashboard-trend-peak-text')).toBe('Busiest: 5 on 9 Dec');
  });

  it('names no busiest period when nothing was raised', async () => {
    const { element } = await render([{ periodStart: '2026-12-08', created: 0, resolved: 2 }]);

    expect(one(element, 'dashboard-trend-peak-text')).toBeNull();
  });

  it('shows both figures of the period nearest the pointer, and hides them when the pointer leaves', async () => {
    const { fixture, element } = await render();
    expect(one(element, 'dashboard-trend-tooltip')).toBeNull();

    // Three periods across 656px of plot: the middle one is at 40 + 328.
    pointAt(fixture, element, 372);
    expect(text(element, 'dashboard-trend-tooltip-title-text')).toBe('9 Dec 2026');
    expect(text(element, 'dashboard-trend-tooltip-created-text')).toBe('5');
    expect(text(element, 'dashboard-trend-tooltip-resolved-text')).toBe('3');
    expect(text(element, 'dashboard-trend-live-text')).toBe('9 Dec 2026: 5 created, 3 resolved');

    pointAt(fixture, element, 3);
    expect(text(element, 'dashboard-trend-tooltip-title-text')).toBe('8 Dec 2026');

    pointAt(fixture, element, 719);
    expect(text(element, 'dashboard-trend-tooltip-resolved-text')).toBe('4');

    element.querySelector('svg')!.dispatchEvent(new MouseEvent('pointerleave'));
    fixture.detectChanges();
    expect(one(element, 'dashboard-trend-tooltip')).toBeNull();
  });

  it('can be read with the arrow keys alone', async () => {
    const { fixture, element } = await render();
    const chart = one(element, 'dashboard-trend-chart')!;
    expect(chart.getAttribute('tabindex')).toBe('0');
    const press = (key: string) => {
      chart.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true }));
      fixture.detectChanges();
    };

    press('ArrowRight');
    expect(text(element, 'dashboard-trend-tooltip-title-text')).toBe('8 Dec 2026');
    press('ArrowRight');
    press('ArrowRight');
    press('ArrowRight');
    expect(text(element, 'dashboard-trend-tooltip-title-text')).toBe('10 Dec 2026');
    press('Home');
    expect(text(element, 'dashboard-trend-tooltip-title-text')).toBe('8 Dec 2026');
    press('End');
    expect(text(element, 'dashboard-trend-tooltip-title-text')).toBe('10 Dec 2026');
    press('ArrowLeft');
    expect(text(element, 'dashboard-trend-tooltip-title-text')).toBe('9 Dec 2026');
    press('Escape');
    expect(one(element, 'dashboard-trend-tooltip')).toBeNull();
  });

  it('starts from the last period when the left arrow is the first key', async () => {
    const { fixture, element } = await render();

    one(element, 'dashboard-trend-chart')!.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'ArrowLeft', bubbles: true }),
    );
    fixture.detectChanges();

    expect(text(element, 'dashboard-trend-tooltip-title-text')).toBe('10 Dec 2026');
  });

  it('leaves other keys to the browser', async () => {
    const { fixture, element } = await render();
    const event = new KeyboardEvent('keydown', { key: 'Tab', bubbles: true, cancelable: true });

    one(element, 'dashboard-trend-chart')!.dispatchEvent(event);
    fixture.detectChanges();

    expect(event.defaultPrevented).toBe(false);
    expect(one(element, 'dashboard-trend-tooltip')).toBeNull();
  });

  it('calls a week a week, in the tooltip, the name and the table', async () => {
    const { fixture, element } = await render(
      [
        { periodStart: '2026-12-07', created: 4, resolved: 2 },
        { periodStart: '2026-12-14', created: 6, resolved: 5 },
      ],
      'Week',
    );

    expect(element.querySelector('svg')!.getAttribute('aria-label')).toContain('per week');
    pointAt(fixture, element, 3);
    expect(text(element, 'dashboard-trend-tooltip-title-text')).toBe('Week of 7 Dec 2026');

    one(element, 'dashboard-trend-table-btn')!.click();
    fixture.detectChanges();
    expect(element.querySelector('table th')?.textContent).toContain('Week');
    expect(all(element, 'dashboard-trend-table-row')[1].textContent).toContain(
      'Week of 14 Dec 2026',
    );
  });

  it('offers every figure as a table, in place of the picture', async () => {
    const { fixture, element } = await render();
    const chartButton = one(element, 'dashboard-trend-chart-btn')!;
    const tableButton = one(element, 'dashboard-trend-table-btn')!;
    expect(chartButton.getAttribute('aria-pressed')).toBe('true');

    tableButton.click();
    fixture.detectChanges();

    expect(tableButton.getAttribute('aria-pressed')).toBe('true');
    expect(chartButton.getAttribute('aria-pressed')).toBe('false');
    expect(one(element, 'dashboard-trend-chart')).toBeNull();
    const rows = all(element, 'dashboard-trend-table-row').map((row) =>
      Array.from(row.querySelectorAll('th, td')).map((cell) => cell.textContent?.trim()),
    );
    expect(rows).toEqual([
      ['8 Dec 2026', '2', '0'],
      ['9 Dec 2026', '5', '3'],
      ['10 Dec 2026', '1', '4'],
    ]);

    chartButton.click();
    fixture.detectChanges();
    expect(one(element, 'dashboard-trend-chart')).not.toBeNull();
    expect(one(element, 'dashboard-trend-table')).toBeNull();
  });

  it('marks every period on a short range and only the latest on a long one', async () => {
    const short = await render();
    expect(short.element.querySelectorAll('svg circle')).toHaveLength(6);

    TestBed.resetTestingModule();
    const long = await render(
      Array.from({ length: 30 }, (_, index) => ({
        periodStart: `2026-11-${String(index + 1).padStart(2, '0')}`,
        created: index % 5,
        resolved: index % 3,
      })),
    );
    expect(long.element.querySelectorAll('svg circle')).toHaveLength(2);
    expect(all(long.element, 'dashboard-trend-point')).toHaveLength(30);
  });

  it('thins the date labels so they never run into each other', async () => {
    const { element } = await render(
      Array.from({ length: 90 }, (_, index) => ({
        periodStart: `2026-10-${String((index % 28) + 1).padStart(2, '0')}`,
        created: 1,
        resolved: 1,
      })),
    );

    const labels = Array.from(element.querySelectorAll('svg text:not(.tabular-nums)')).filter(
      (item) => !item.getAttribute('font-weight'),
    );
    expect(labels.length).toBeGreaterThan(2);
    expect(labels.length).toBeLessThanOrEqual(9);
  });

  it('draws a single period without breaking', async () => {
    const { fixture, element } = await render([
      { periodStart: '2026-12-08', created: 3, resolved: 1 },
    ]);

    expect(all(element, 'dashboard-trend-point')).toHaveLength(1);
    pointAt(fixture, element, 500);
    expect(text(element, 'dashboard-trend-tooltip-created-text')).toBe('3');
  });
});
