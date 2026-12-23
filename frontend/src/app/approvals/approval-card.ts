import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Observable, finalize } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { ApproverType, PendingApproval } from '../core/api/requests.models';
import { RequestsService } from '../core/api/requests.service';
import { Notifier } from '../core/ui/notifier';
import { Icon } from '../shared/ui/icon';

const APPROVER_TYPE: Record<ApproverType, string> = {
  ReportingManager: 'Reporting Manager',
  AdminFallback: 'Admin (no reporting manager)',
  Admin: 'Admin',
};

/** One request waiting for a decision (design: pending_approvals). Approve at once, or give the reason to reject. */
@Component({
  selector: 'app-approval-card',
  imports: [DatePipe, Icon, RouterLink],
  template: `
    @let card = item();
    <article class="card flex flex-col gap-gutter-lg p-gutter-xl" data-testid="approval-card">
      <header
        class="flex flex-wrap items-start justify-between gap-gutter-md border-b border-outline-variant pb-gutter-md"
      >
        <div class="flex flex-col gap-gutter-xs">
          <div class="flex flex-wrap items-center gap-gutter-sm">
            <span
              class="rounded-sm bg-surface-variant px-gutter-sm py-0.5 font-mono text-mono-md tabular-nums text-primary"
              data-testid="approval-card-reference-text"
              >{{ card.reference }}</span
            >
            <span
              class="inline-flex items-center rounded-sm border border-warning/20 bg-warning-container px-2.5 py-0.5 font-label text-label-md text-on-warning-container"
              >Blocked · Approval</span
            >
            @if (card.isOverdue) {
              <span
                class="inline-flex items-center gap-gutter-xs rounded-sm border border-error/30 bg-error-container px-2.5 py-0.5 font-label text-label-md text-on-error-container"
                data-testid="approval-card-overdue-chip"
              >
                <app-icon name="error" [size]="14" />
                Waiting too long
              </span>
            }
            <span
              class="font-body text-body-sm text-on-surface-variant"
              data-testid="approval-card-requester-text"
            >
              {{ card.subCategory }} · Requested by
              <strong class="font-semibold text-on-surface">{{ card.requesterName }}</strong>
            </span>
          </div>
          <h2
            class="font-title text-title-lg text-on-surface"
            data-testid="approval-card-title-text"
          >
            {{ card.title }}
          </h2>
        </div>
        <span
          class="font-mono text-mono-sm tabular-nums text-on-surface-variant"
          data-testid="approval-card-requested-text"
        >
          Requested {{ card.requestedAt | date: 'dd MMM yyyy, HH:mm' }}
        </span>
      </header>

      @if (card.aiSummary) {
        <div
          class="flex flex-col gap-gutter-xs rounded-sm border border-primary/20 bg-surface-container-low p-gutter-md"
        >
          <div class="flex items-center gap-gutter-xs">
            <app-icon name="auto_awesome" [size]="16" class="text-primary" />
            <span class="font-label text-label-md text-primary">AI-generated summary</span>
          </div>
          <p
            class="whitespace-pre-line font-body text-body-md text-on-surface"
            data-testid="approval-card-ai-summary-text"
          >
            {{ card.aiSummary }}
          </p>
        </div>
      }

      @if (card.kind === 'AssigneeHold') {
        <p class="font-body text-body-md text-on-surface" data-testid="approval-card-hold-text">
          <strong class="font-semibold">{{
            card.requestedByAssigneeName ?? 'The Assignee'
          }}</strong>
          put this request on hold and needs your approval to continue. The SLA clock is paused
          until you decide.
        </p>
        @if (card.requestNote) {
          <div class="flex flex-col gap-gutter-xs">
            <span class="font-label text-label-md text-on-surface-variant"
              >Why approval is needed</span
            >
            <p
              class="max-w-prose whitespace-pre-line rounded-sm bg-surface-container-low px-gutter-md py-gutter-sm font-body text-body-md text-on-surface"
              data-testid="approval-card-note-text"
            >
              {{ card.requestNote }}
            </p>
          </div>
        }
      }

      <div class="grid grid-cols-1 gap-gutter-md sm:grid-cols-2 md:grid-cols-4">
        @if (card.vpnStartDate) {
          <div class="flex flex-col gap-0.5">
            <span class="font-label text-label-md text-on-surface-variant">Start date</span>
            <span
              class="font-mono text-mono-md tabular-nums text-on-surface"
              data-testid="approval-card-start-text"
              >{{ card.vpnStartDate | date: 'dd MMM yyyy' }}</span
            >
          </div>
          <div class="flex flex-col gap-0.5">
            <span class="font-label text-label-md text-on-surface-variant">Duration</span>
            <span
              class="font-body text-body-md text-on-surface"
              data-testid="approval-card-duration-text"
            >
              {{ card.vpnDurationMonths === 1 ? '1 month' : card.vpnDurationMonths + ' months'
              }}{{ card.vpnDurationMonths === 3 ? ' (max allowed)' : '' }}
            </span>
          </div>
          @if (card.vpnEndDate) {
            <div class="flex flex-col gap-0.5">
              <span class="font-label text-label-md text-on-surface-variant">Projected expiry</span>
              <span
                class="font-mono text-mono-md tabular-nums text-on-surface"
                data-testid="approval-card-expiry-text"
                >{{ card.vpnEndDate | date: 'dd MMM yyyy' }}</span
              >
            </div>
          }
        }
        @if (card.targetSystem) {
          <div class="flex flex-col gap-0.5">
            <span class="font-label text-label-md text-on-surface-variant"
              >System or application</span
            >
            <span
              class="font-body text-body-md text-on-surface"
              data-testid="approval-card-system-text"
              >{{ card.targetSystem }}</span
            >
          </div>
        }
        <div class="flex flex-col gap-0.5">
          <span class="font-label text-label-md text-on-surface-variant">Approver type</span>
          <span
            class="font-body text-body-md text-on-surface"
            data-testid="approval-card-approver-type-text"
            >{{ approverType(card.approverType) }}</span
          >
        </div>
      </div>

      <div class="flex flex-col gap-gutter-xs">
        <span class="font-label text-label-md text-on-surface-variant">{{
          card.vpnStartDate ? 'Original requester justification' : 'What was asked'
        }}</span>
        <p
          class="max-w-prose whitespace-pre-line font-body text-body-md text-on-surface"
          data-testid="approval-card-justification-text"
        >
          {{ card.justification }}
        </p>
      </div>

      @if (rejecting()) {
        <div
          class="flex flex-col gap-gutter-sm rounded-sm border border-error/30 bg-error-container p-gutter-md"
          data-testid="approval-card-reject-box"
        >
          <label class="flex flex-col gap-gutter-xs">
            <span class="font-label text-label-md text-on-error-container"
              >Rejection reason (required, closes the request permanently)</span
            >
            <input
              type="text"
              class="field-control"
              maxlength="1000"
              placeholder="Explain why this request is rejected..."
              [value]="reason()"
              (input)="reason.set($any($event.target).value)"
              data-testid="approval-card-reject-input"
            />
          </label>
          <div class="flex flex-wrap justify-end gap-gutter-sm">
            <button
              type="button"
              class="btn-ghost"
              (click)="cancelReject()"
              [disabled]="busy()"
              data-testid="approval-card-reject-cancel-btn"
            >
              Cancel
            </button>
            <button
              type="button"
              class="btn-danger"
              (click)="reject()"
              [disabled]="busy()"
              data-testid="approval-card-reject-confirm-btn"
            >
              Confirm rejection
            </button>
          </div>
        </div>
      }

      @if (error(); as message) {
        <div
          role="alert"
          class="flex items-start gap-gutter-sm rounded-sm border border-error/30 bg-error-container px-gutter-md py-gutter-sm"
        >
          <app-icon name="error" [size]="18" class="mt-0.5 text-on-error-container" />
          <span
            class="font-body text-body-sm text-on-error-container"
            data-testid="approval-card-error-text"
            >{{ message }}</span
          >
        </div>
      }

      <footer
        class="flex flex-wrap items-center justify-between gap-gutter-md border-t border-outline-variant pt-gutter-md"
      >
        <a
          [routerLink]="['/requests', card.requestId]"
          class="font-label text-label-md text-primary hover:underline"
          data-testid="approval-card-open-link"
        >
          View full request &amp; history
        </a>
        <div class="flex items-center gap-gutter-sm">
          <button
            type="button"
            class="btn-secondary text-error"
            (click)="startReject()"
            [disabled]="busy()"
            data-testid="approval-card-reject-btn"
          >
            <app-icon name="close" [size]="18" />
            Reject
          </button>
          <button
            type="button"
            class="btn-primary"
            (click)="approve()"
            [disabled]="busy()"
            data-testid="approval-card-approve-btn"
          >
            <app-icon name="check" [size]="18" />
            {{ card.kind === 'AssigneeHold' ? 'Approve & resume' : 'Approve & auto-assign' }}
          </button>
        </div>
      </footer>
    </article>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ApprovalCard {
  private readonly requestsService = inject(RequestsService);
  private readonly notifier = inject(Notifier);

  readonly item = input.required<PendingApproval>();
  /** The request was decided here: the list drops the card. */
  readonly decided = output<void>();
  /** Someone else decided first, or the request moved: the list loads again. */
  readonly stale = output<void>();

  protected readonly rejecting = signal(false);
  protected readonly reason = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected approverType(type: ApproverType): string {
    return APPROVER_TYPE[type];
  }

  protected startReject(): void {
    this.error.set(null);
    this.rejecting.set(true);
  }

  protected cancelReject(): void {
    this.rejecting.set(false);
    this.reason.set('');
    this.error.set(null);
  }

  protected approve(): void {
    const card = this.item();
    this.run(this.requestsService.approve(card.requestId, null, null), (updated) =>
      this.notifier.success(
        updated.assigneeName
          ? `${card.reference} approved and assigned to ${updated.assigneeName}.`
          : `${card.reference} approved. Nobody was available, so the Admins were told.`,
      ),
    );
  }

  protected reject(): void {
    const reason = this.reason().trim();
    if (!reason) {
      this.error.set('Say why you are rejecting the request.');
      return;
    }

    const card = this.item();
    this.run(this.requestsService.reject(card.requestId, reason, null), () =>
      this.notifier.success(`${card.reference} was rejected and closed.`),
    );
  }

  private run<T>(call: Observable<T>, onDone: (result: T) => void): void {
    if (this.busy()) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    call.pipe(finalize(() => this.busy.set(false))).subscribe({
      next: (result) => {
        onDone(result);
        this.decided.emit();
      },
      error: (error: unknown) => {
        const problem = toApiProblem(error);
        this.error.set(
          problem.errors
            ? Object.values(problem.errors).flat().join(' ')
            : (problem.detail ?? 'The decision could not be saved.'),
        );
        if (problem.status === 409 || problem.status === 404) {
          // Someone else decided first, or the request moved on. Say so, and let the list show what is left.
          this.notifier.error(problem.detail ?? 'This request was just decided by someone else.');
          this.stale.emit();
        }
      },
    });
  }
}
