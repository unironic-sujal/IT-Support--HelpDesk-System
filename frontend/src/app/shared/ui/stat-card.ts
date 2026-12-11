import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { Icon } from './icon';
import { IconName } from './icon-names';

type StatTone = 'info' | 'warning' | 'success' | 'error' | 'primary';

const TONES: Record<StatTone, string> = {
  info: 'bg-info-container text-on-info-container',
  warning: 'bg-warning-container text-on-warning-container',
  success: 'bg-success-container text-on-success-container',
  error: 'bg-error-container text-on-error-container',
  primary: 'bg-surface-variant text-primary',
};

/** One number with a caption and an icon, as in the My Requests summary strip. */
@Component({
  selector: 'app-stat-card',
  imports: [Icon],
  template: `
    <article class="card flex h-full items-center justify-between p-gutter-lg">
      <div class="flex flex-col gap-gutter-xs">
        <span class="font-label text-label-md text-on-surface-variant">{{ label() }}</span>
        <span class="font-headline text-headline-lg tabular-nums" [class]="emphasis() ? 'text-error' : 'text-on-surface'" data-testid="stat-card-value-text">{{ value() }}</span>
      </div>
      <div class="flex h-10 w-10 items-center justify-center rounded-sm" [class]="toneClass()">
        <app-icon [name]="icon()" [size]="20" />
      </div>
    </article>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StatCard {
  readonly label = input.required<string>();
  readonly value = input.required<number | string>();
  readonly icon = input.required<IconName>();
  readonly tone = input<StatTone>('info');
  /** Shows the number in the error colour, for a count that needs attention. */
  readonly emphasis = input(false);

  protected readonly toneClass = computed(() => TONES[this.tone()]);
}
