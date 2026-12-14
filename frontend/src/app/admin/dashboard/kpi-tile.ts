import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { Icon } from '../../shared/ui/icon';
import { Delta } from './chart-math';
import { Sparkline } from './sparkline';

const DELTA_TONES = {
  good: 'text-success',
  bad: 'text-error',
  neutral: 'text-on-surface-variant',
};

/**
 * One headline figure of a range: the label, the figure, how it moved against the stretch before (in words and an arrow, colour only
 * as a hint), a line about it and, where the data has one, a sparkline of the figure over the range.
 */
@Component({
  selector: 'app-kpi-tile',
  imports: [Icon, Sparkline],
  template: `
    <article
      class="card flex h-full flex-col gap-gutter-xs p-gutter-lg"
      [attr.data-testid]="testId() + '-tile'"
    >
      <span class="font-label text-label-md text-on-surface-variant">{{ label() }}</span>
      <span
        class="font-headline text-headline-lg text-on-surface"
        [attr.data-testid]="testId() + '-value-text'"
        >{{ value() }}</span
      >

      <p
        class="flex min-h-5 flex-wrap items-center gap-x-gutter-xs font-label text-label-md"
        [attr.data-testid]="testId() + '-delta-text'"
      >
        @if (delta(); as change) {
          <span class="inline-flex items-center gap-0.5 tabular-nums" [class]="deltaClass()">
            @if (change.direction !== 'flat') {
              <app-icon
                [name]="change.direction === 'up' ? 'arrow_upward' : 'arrow_downward'"
                [size]="14"
              />
            }
            {{ change.text }}
          </span>
          <span class="text-on-surface-variant">{{ context() }}</span>
        } @else {
          <span class="text-on-surface-variant">Nothing to compare with yet</span>
        }
      </p>

      @if (caption()) {
        <p
          class="font-body text-body-sm text-on-surface-variant"
          [attr.data-testid]="testId() + '-caption-text'"
        >
          {{ caption() }}
        </p>
      }

      @if (series(); as values) {
        <div class="mt-auto pt-gutter-sm">
          <app-sparkline [values]="values" [tone]="seriesTone()" />
        </div>
      }
    </article>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class KpiTile {
  readonly label = input.required<string>();
  readonly value = input.required<string>();
  readonly delta = input<Delta | null>(null);
  /** What the change is measured against: "vs the previous 30 days". */
  readonly context = input('');
  readonly caption = input<string | null>(null);
  readonly series = input<number[] | null>(null);
  readonly seriesTone = input<'created' | 'resolved'>('created');
  /** The start of the test ids: `dashboard-trend-created` gives `-tile`, `-value-text`, `-delta-text` and `-caption-text`. */
  readonly testId = input.required<string>();

  protected readonly deltaClass = computed(() => DELTA_TONES[this.delta()?.tone ?? 'neutral']);
}
