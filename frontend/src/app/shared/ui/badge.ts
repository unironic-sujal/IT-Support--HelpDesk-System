import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

export type BadgeTone = 'neutral' | 'info' | 'success' | 'warning' | 'error' | 'critical' | 'primary';

const BASE = 'inline-flex items-center rounded-sm border px-2.5 py-0.5 font-label text-label-md whitespace-nowrap';

const TONES: Record<BadgeTone, string> = {
  neutral: 'border-outline-variant bg-surface-container text-on-surface',
  info: 'border-info/20 bg-info-container text-on-info-container',
  success: 'border-success/20 bg-success-container text-on-success-container',
  warning: 'border-warning/20 bg-warning-container text-on-warning-container',
  error: 'border-error/20 bg-error-container text-on-error-container',
  critical: 'border-error bg-error text-on-error',
  primary: 'border-primary/20 bg-surface-variant text-primary',
};

/** The class list of a badge, for components that render the badge span themselves. */
export function badgeClasses(tone: BadgeTone): string {
  return `${BASE} ${TONES[tone]}`;
}

@Component({
  selector: 'app-badge',
  template: `<span [class]="classes()"><ng-content /></span>`,
  host: { class: 'inline-flex' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Badge {
  readonly tone = input<BadgeTone>('neutral');

  protected readonly classes = computed(() => badgeClasses(this.tone()));
}
