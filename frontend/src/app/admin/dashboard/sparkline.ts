import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { areaPath, linePath } from './chart-math';

const WIDTH = 120;
const HEIGHT = 32;
const TOP = 4;
const BOTTOM = 28;

/** A few words of trend beside a figure: the line of the values over time on a zero baseline, 2px, with a wash under it. Decorative. */
@Component({
  selector: 'app-sparkline',
  template: `
    @if (paths(); as shape) {
      <svg
        class="block h-8 w-full"
        [attr.viewBox]="'0 0 ' + width + ' ' + height"
        preserveAspectRatio="none"
        aria-hidden="true"
        focusable="false"
      >
        <path
          [attr.d]="shape.area"
          [class]="tone() === 'resolved' ? 'fill-chart-2/10' : 'fill-chart-1/10'"
        />
        <path
          [attr.d]="shape.line"
          fill="none"
          stroke-width="2"
          stroke-linejoin="round"
          stroke-linecap="round"
          vector-effect="non-scaling-stroke"
          [class]="tone() === 'resolved' ? 'stroke-chart-2' : 'stroke-chart-1'"
        />
      </svg>
    }
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Sparkline {
  readonly values = input.required<number[]>();
  readonly tone = input<'created' | 'resolved'>('created');

  protected readonly width = WIDTH;
  protected readonly height = HEIGHT;

  protected readonly paths = computed(() => {
    const values = this.values();
    if (values.length < 2) {
      return null;
    }

    const peak = Math.max(...values);
    const points = values.map((value, index) => ({
      x: (index * WIDTH) / (values.length - 1),
      y: peak === 0 ? BOTTOM : BOTTOM - (value / peak) * (BOTTOM - TOP),
    }));
    return { line: linePath(points), area: areaPath(points, BOTTOM) };
  });
}
