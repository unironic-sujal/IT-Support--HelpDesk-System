import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { finalize, forkJoin } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { HistoryEntry, RequestDetail } from '../core/api/requests.models';
import { RequestsService } from '../core/api/requests.service';
import { AuthService } from '../core/auth/auth.service';
import { formatSlaShort } from '../core/format/duration';
import { PriorityBadge } from '../shared/badges/priority-badge';
import { StatusBadge, statusLabel } from '../shared/badges/status-badge';
import { Icon } from '../shared/ui/icon';
import { EmptyState, ErrorState } from '../shared/ui/state-panels';
import { HoldReason, RequestStatus } from '../core/api/requests.models';

const HOLD_NOTICES: Record<HoldReason, string> = {
  Approval: 'This request is on hold until it is approved. Work resumes as soon as the approval is recorded.',
  Information: 'Support is waiting for more information from you. Reply on the request to move it forward.',
  ThirdParty: 'This request is waiting on an outside party. It stays on hold until they respond.',
};

@Component({
  selector: 'app-request-detail-page',
  imports: [DatePipe, EmptyState, ErrorState, Icon, PriorityBadge, RouterLink, StatusBadge],
  templateUrl: './request-detail-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RequestDetailPage {
  private readonly route = inject(ActivatedRoute);
  private readonly requestsService = inject(RequestsService);
  private readonly auth = inject(AuthService);

  protected readonly loading = signal(true);
  protected readonly notFound = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly detail = signal<RequestDetail | null>(null);
  protected readonly history = signal<HistoryEntry[]>([]);

  /** Newest first, so the latest change is at the top of the sidebar. */
  protected readonly timeline = computed(() => [...this.history()].reverse());

  protected readonly backPath = computed(() => {
    const user = this.auth.user();
    return user ? this.auth.landingPath(user.role) : '/login';
  });

  protected readonly backLabel = computed(() => {
    switch (this.auth.user()?.role) {
      case 'Assignee':
        return 'Back to Assigned Requests';
      case 'Admin':
        return 'Back to Dashboard';
      default:
        return 'Back to My Requests';
    }
  });

  protected readonly holdNotice = computed(() => {
    const request = this.detail();
    return request?.holdReason ? HOLD_NOTICES[request.holdReason] : null;
  });

  constructor() {
    this.load(Number(this.route.snapshot.paramMap.get('id')));
  }

  protected slaTarget(request: RequestDetail): string {
    return `${formatSlaShort(request.slaTargetMinutes)} (${request.priority})`;
  }

  protected describeEvent(entry: HistoryEntry, request: RequestDetail): string {
    const statusText = (value: string | null) => (value ? statusLabel(value as RequestStatus, null) : 'unknown');

    switch (entry.eventType) {
      case 'Created':
        return `Request ${request.reference} created`;
      case 'StatusChanged':
        return `Status changed: ${statusText(entry.oldValue)} to ${statusText(entry.newValue)}`;
      case 'PriorityChanged':
        return `Priority changed: ${entry.oldValue ?? 'unknown'} to ${entry.newValue ?? 'unknown'}`;
      case 'Assigned':
        return entry.newValue ? `Assigned to ${entry.newValue}` : 'Assignee removed';
      case 'ApprovalRequested':
        return 'Approval requested';
      case 'Approved':
        return 'Approved';
      case 'Rejected':
        return 'Rejected';
      case 'Reopened':
        return 'Request reopened';
      case 'ReminderSent':
        return 'Reminder sent';
      case 'VpnExpirySet':
        return 'VPN expiry date set';
      default:
        return entry.reason ?? entry.eventType;
    }
  }

  protected isMilestone(entry: HistoryEntry): boolean {
    return entry.eventType === 'StatusChanged' || entry.eventType === 'Approved' || entry.eventType === 'Rejected';
  }

  protected reload(): void {
    this.load(Number(this.route.snapshot.paramMap.get('id')));
  }

  private load(id: number): void {
    this.loading.set(true);
    this.errorMessage.set(null);
    this.notFound.set(false);

    forkJoin({ detail: this.requestsService.getById(id), history: this.requestsService.getHistory(id) })
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: ({ detail, history }) => {
          this.detail.set(detail);
          this.history.set(history);
        },
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          if (problem.status === 404) {
            this.notFound.set(true);
          } else {
            this.errorMessage.set(problem.detail ?? 'The request could not be loaded.');
          }
        },
      });
  }
}
