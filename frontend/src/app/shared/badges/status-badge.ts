import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { RequestStatus } from '../../core/api/requests.models';

const VIEWS: Record<RequestStatus, { label: string; css: string }> = {
  New: { label: 'New', css: 'status-new' },
  InProgress: { label: 'In Progress', css: 'status-progress' },
  BlockedWaitingForApproval: { label: 'Blocked / Waiting for Approval', css: 'status-blocked' },
  Resolved: { label: 'Resolved', css: 'status-resolved' },
};

@Component({
  selector: 'app-status-badge',
  template: `<span [class]="cssClass()" data-testid="request-status-badge">{{ label() }}</span>`,
  styles: `
    .badge {
      display: inline-block;
      padding: 2px 10px;
      border-radius: 12px;
      font-size: 12px;
      font-weight: 600;
    }
    .status-new { background: #e0e0e0; color: #1f1f1f; }
    .status-progress { background: #0d47a1; color: #ffffff; }
    .status-blocked { background: #ffe082; color: #1f1f1f; }
    .status-resolved { background: #1b5e20; color: #ffffff; }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StatusBadge {
  readonly status = input.required<RequestStatus>();

  protected readonly label = computed(() => VIEWS[this.status()].label);
  protected readonly cssClass = computed(() => `badge ${VIEWS[this.status()].css}`);
}