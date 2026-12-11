import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { HoldReason, RequestStatus } from '../../core/api/requests.models';
import { BadgeTone, badgeClasses } from '../ui/badge';

const HOLD_LABELS: Record<HoldReason, string> = {
  Approval: 'Approval',
  Information: 'Information',
  ThirdParty: 'Third party',
};

export function statusLabel(status: RequestStatus, holdReason: HoldReason | null | undefined): string {
  switch (status) {
    case 'New':
      return 'New';
    case 'InProgress':
      return 'In Progress';
    case 'Resolved':
      return 'Resolved';
    case 'BlockedWaitingForApproval':
      return holdReason ? `Blocked · ${HOLD_LABELS[holdReason]}` : 'Blocked / Waiting';
  }
}

const TONES: Record<RequestStatus, BadgeTone> = {
  New: 'info',
  InProgress: 'info',
  BlockedWaitingForApproval: 'warning',
  Resolved: 'success',
};

/** The status as text, with the hold reason while a request is blocked (US-7.6). */
@Component({
  selector: 'app-status-badge',
  template: `<span [class]="classes()" data-testid="request-status-badge">{{ label() }}</span>`,
  host: { class: 'inline-flex' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StatusBadge {
  readonly status = input.required<RequestStatus>();
  readonly holdReason = input<HoldReason | null>(null);

  protected readonly label = computed(() => statusLabel(this.status(), this.holdReason()));
  protected readonly classes = computed(() => badgeClasses(TONES[this.status()]));
}
