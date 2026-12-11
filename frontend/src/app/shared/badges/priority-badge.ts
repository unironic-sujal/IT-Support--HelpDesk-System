import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { Priority } from '../../core/api/requests.models';
import { BadgeTone, badgeClasses } from '../ui/badge';

const TONES: Record<Priority, BadgeTone> = {
  Critical: 'critical',
  High: 'error',
  Medium: 'warning',
  Low: 'neutral',
};

/** The priority as text on a coloured badge, so the level is never shown by colour alone (US-5.4). */
@Component({
  selector: 'app-priority-badge',
  template: `<span [class]="classes()" data-testid="request-priority-badge">{{ priority() }}</span>`,
  host: { class: 'inline-flex' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PriorityBadge {
  readonly priority = input.required<Priority>();

  protected readonly classes = computed(() => badgeClasses(TONES[this.priority()]));
}
