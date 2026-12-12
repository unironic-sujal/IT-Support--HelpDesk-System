import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { finalize } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { ApprovalsService } from '../core/api/approvals.service';
import { PendingApproval } from '../core/api/requests.models';
import { PageHeader } from '../shared/ui/page-header';
import { EmptyState, ErrorState } from '../shared/ui/state-panels';
import { ApprovalCard } from './approval-card';

/** Requests waiting for the signed-in manager's (or Admin's) decision, oldest first (design: pending_approvals). */
@Component({
  selector: 'app-pending-approvals-page',
  imports: [ApprovalCard, EmptyState, ErrorState, PageHeader],
  template: `
    <div class="flex flex-col gap-gutter-lg animate-enter">
      <app-page-header
        heading="Pending Approvals"
        subheading="Approving routes the request to an available IT Assignee automatically. Rejecting closes the request and blocks reopening."
        titleTestId="approvals-title-text"
      >
        @if (!loading() && !errorMessage()) {
          <span
            class="rounded-sm border border-outline-variant bg-surface-container-low px-gutter-md py-gutter-xs font-mono text-mono-sm tabular-nums text-on-surface-variant"
            data-testid="approvals-count-text"
          >
            {{ items().length }} awaiting decision · Reminder at {{ reminderDays() }} working days
          </span>
        }
      </app-page-header>

      @if (loading()) {
        <div
          class="card flex flex-col gap-gutter-md p-gutter-xl"
          aria-busy="true"
          data-testid="approvals-loading"
        >
          <span
            class="h-6 w-1/3 animate-[skeleton-pulse_1.4s_ease-in-out_infinite] rounded-sm bg-surface-container-high"
          ></span>
          <span
            class="h-4 w-full animate-[skeleton-pulse_1.4s_ease-in-out_infinite] rounded-sm bg-surface-container-high"
          ></span>
          <span
            class="h-4 w-4/5 animate-[skeleton-pulse_1.4s_ease-in-out_infinite] rounded-sm bg-surface-container-high"
          ></span>
        </div>
      } @else if (errorMessage(); as message) {
        <div class="card" data-testid="approvals-error">
          <app-error-state
            heading="The approvals could not be loaded"
            [message]="message"
            (retry)="load()"
          />
        </div>
      } @else if (items().length === 0) {
        <div class="card" data-testid="approvals-empty-card">
          <app-empty-state
            icon="task_alt"
            heading="Nothing is waiting for you"
            message="When someone asks you to approve a request, it appears here and in your email."
          />
        </div>
      } @else {
        <div class="flex flex-col gap-gutter-lg" data-testid="approvals-list">
          @for (item of items(); track item.approvalId) {
            <app-approval-card [item]="item" (decided)="afterDecision()" (stale)="load(false)" />
          }
        </div>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PendingApprovalsPage {
  private readonly approvals = inject(ApprovalsService);

  protected readonly loading = signal(true);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly items = signal<PendingApproval[]>([]);
  protected readonly reminderDays = computed(
    () => this.approvals.summary()?.reminderAfterWorkingDays ?? 2,
  );

  constructor() {
    this.load();
  }

  protected load(showSpinner = true): void {
    if (showSpinner) {
      this.loading.set(true);
    }
    this.errorMessage.set(null);

    this.approvals
      .getPending()
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: (items) => {
          this.items.set(items);
          this.approvals.refresh();
        },
        error: (error: unknown) =>
          this.errorMessage.set(toApiProblem(error).detail ?? 'The approvals could not be loaded.'),
      });
  }

  /** A decision was saved: show what is left, and let the menu count catch up. */
  protected afterDecision(): void {
    this.load(false);
  }
}
