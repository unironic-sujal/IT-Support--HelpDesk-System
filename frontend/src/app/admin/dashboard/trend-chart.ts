import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  afterNextRender,
  computed,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { ReportGranularity, VolumePoint } from '../../core/api/reports.models';
import { areaPath, linePath, longDate, niceScale, shortDate } from './chart-math';

const HEIGHT = 264;
const MARGIN = { top: 20, right: 24, bottom: 30, left: 40 };
/** The widest a label on the date axis is, with room around it. */
const LABEL_SPACE = 76;
/** Up to this many periods each get a marker on the line; beyond it the line alone is clearer. */
const MARKED_UP_TO = 14;

/**
 * Requests created and resolved per day or week, as two lines, with a wash under the created line. A hairline follows the pointer to
 * the nearest period and a tooltip lists both figures; the arrow keys do the same from the keyboard. Every figure is also in the table
 * view. Colours come from the chart tokens, so it reads in the light and the dark theme.
 */
@Component({
  selector: 'app-trend-chart',
  templateUrl: './trend-chart.html',
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TrendChart {
  private readonly destroyRef = inject(DestroyRef);
  private readonly frame = viewChild.required<ElementRef<HTMLElement>>('frame');

  readonly points = input.required<VolumePoint[]>();
  readonly granularity = input<ReportGranularity>('Day');

  protected readonly height = HEIGHT;
  protected readonly margin = MARGIN;
  protected readonly width = signal(720);
  protected readonly active = signal<number | null>(null);
  protected readonly showTable = signal(false);

  protected readonly unit = computed(() => (this.granularity() === 'Week' ? 'week' : 'day'));

  protected readonly geometry = computed(() => {
    const points = this.points();
    const count = points.length;
    const innerWidth = Math.max(1, this.width() - MARGIN.left - MARGIN.right);
    const innerHeight = HEIGHT - MARGIN.top - MARGIN.bottom;
    const baseline = MARGIN.top + innerHeight;
    const peak = Math.max(0, ...points.flatMap((point) => [point.created, point.resolved]));
    const scale = niceScale(peak);

    const x = (index: number) =>
      count <= 1 ? MARGIN.left + innerWidth / 2 : MARGIN.left + (index * innerWidth) / (count - 1);
    const y = (value: number) => baseline - (value / scale.top) * innerHeight;
    const created = points.map((point, index) => ({ x: x(index), y: y(point.created) }));
    const resolved = points.map((point, index) => ({ x: x(index), y: y(point.resolved) }));

    const every = Math.max(1, Math.ceil(count / Math.max(2, Math.floor(innerWidth / LABEL_SPACE))));
    const slot = count <= 1 ? innerWidth : innerWidth / (count - 1);
    const busiest = points.reduce(
      (best, point, index) => (point.created > points[best].created ? index : best),
      0,
    );

    return {
      baseline,
      innerWidth,
      slot,
      created,
      resolved,
      createdLine: linePath(created),
      createdArea: areaPath(created, baseline),
      resolvedLine: linePath(resolved),
      ticks: scale.ticks.map((value) => ({ value, y: y(value) })),
      labels: points.flatMap((point, index) =>
        index % every === 0 ? [{ index, x: x(index), text: shortDate(point.periodStart) }] : [],
      ),
      marked: count <= MARKED_UP_TO,
      peak:
        count > 0 && points[busiest].created > 0
          ? {
              index: busiest,
              ...created[busiest],
              value: points[busiest].created,
              text: shortDate(points[busiest].periodStart),
            }
          : null,
    };
  });

  /** The period under the pointer or the keyboard, with where to put its tooltip. */
  protected readonly current = computed(() => {
    const index = this.active();
    const points = this.points();
    if (index === null || index >= points.length) {
      return null;
    }

    const geometry = this.geometry();
    const point = points[index];
    const week = this.granularity() === 'Week';
    return {
      index,
      point,
      title: week ? `Week of ${longDate(point.periodStart)}` : longDate(point.periodStart),
      x: geometry.created[index].x,
      createdY: geometry.created[index].y,
      resolvedY: geometry.resolved[index].y,
      tooltipLeft: Math.min(
        Math.max(geometry.created[index].x, 84),
        Math.max(84, this.width() - 84),
      ),
    };
  });

  protected readonly summary = computed(() => {
    const points = this.points();
    const created = points.reduce((sum, point) => sum + point.created, 0);
    const resolved = points.reduce((sum, point) => sum + point.resolved, 0);
    const range =
      points.length > 0
        ? ` from ${shortDate(points[0].periodStart)} to ${shortDate(points[points.length - 1].periodStart)}`
        : '';
    return `Requests created and resolved per ${this.unit()}${range}: ${created} created and ${resolved} resolved. The table view lists every ${this.unit()}.`;
  });

  protected readonly liveText = computed(() => {
    const current = this.current();
    return current
      ? `${current.title}: ${current.point.created} created, ${current.point.resolved} resolved`
      : '';
  });

  constructor() {
    afterNextRender(() => {
      const element = this.frame().nativeElement;
      const measure = (value: number) => {
        if (value > 0) {
          this.width.set(Math.floor(value));
        }
      };
      measure(element.clientWidth);
      if (typeof ResizeObserver !== 'undefined') {
        const observer = new ResizeObserver((entries) => measure(entries[0].contentRect.width));
        observer.observe(element);
        this.destroyRef.onDestroy(() => observer.disconnect());
      }
    });
  }

  protected move(event: MouseEvent): void {
    const bounds = (event.currentTarget as Element).getBoundingClientRect();
    const count = this.points().length;
    if (count === 0) {
      return;
    }

    const innerWidth = this.geometry().innerWidth;
    const ratio = (event.clientX - bounds.left - MARGIN.left) / innerWidth;
    this.active.set(
      count === 1 ? 0 : Math.min(count - 1, Math.max(0, Math.round(ratio * (count - 1)))),
    );
  }

  protected leave(): void {
    this.active.set(null);
  }

  protected key(event: KeyboardEvent): void {
    const count = this.points().length;
    const index = this.active();
    const next: Record<string, number | null> = {
      ArrowRight: index === null ? 0 : Math.min(count - 1, index + 1),
      ArrowLeft: index === null ? count - 1 : Math.max(0, index - 1),
      Home: 0,
      End: count - 1,
      Escape: null,
    };
    if (count === 0 || !(event.key in next)) {
      return;
    }

    event.preventDefault();
    this.active.set(next[event.key]);
  }

  protected periodText(point: VolumePoint): string {
    return this.granularity() === 'Week'
      ? `Week of ${longDate(point.periodStart)}`
      : longDate(point.periodStart);
  }
}
