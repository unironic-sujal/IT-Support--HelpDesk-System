import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { Priority } from '../../core/api/requests.models';

@Component({
  selector: 'app-priority-badge',
  template: `<span [class]="cssClass()" data-testid="request-priority-badge">{{ priority() }}</span>`,
  styles: `
    .badge {
      display: inline-block;
      padding: 2px 10px;
      border-radius: 12px;
      font-size: 12px;
      font-weight: 600;
    }
    .priority-critical { background: #b3261e; color: #ffffff; }
    .priority-high { background: #bf360c; color: #ffffff; }
    .priority-medium { background: #ffe082; color: #1f1f1f; }
    .priority-low { background: #1b5e20; color: #ffffff; }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PriorityBadge {
  readonly priority = input.required<Priority>();

  protected readonly cssClass = computed(() => `badge priority-${this.priority().toLowerCase()}`);
}