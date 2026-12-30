import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { finalize } from 'rxjs';
import { toApiProblem } from '../../core/api/api-problem';
import { RequestDetail } from '../../core/api/requests.models';
import { RequestsService } from '../../core/api/requests.service';
import { Notifier } from '../../core/ui/notifier';
import { Icon } from '../../shared/ui/icon';

/**
 * An Assignee asked for the request to be given to someone else, and an Admin has not decided yet. The Admin reads why and
 * reassigns it or leaves it; the Assignee sees that it waits and can take it back. The API sends it to support staff only.
 */
@Component({
  selector: 'app-reassign-ask-card',
  imports: [DatePipe, Icon],
  template: `
    @if (request().reassignAsk; as ask) {
      <section
        class="flex flex-col gap-gutter-md rounded-md border border-info/30 bg-info-container p-gutter-md text-on-info-container"
        aria-label="Asked to reassign"
        data-testid="reassign-ask-card"
      >
        <div class="flex items-start gap-gutter-sm">
          <app-icon name="sync_alt" [size]="20" />
          <div class="flex min-w-0 flex-col gap-gutter-xs">
            <h2 class="font-title text-title-md" data-testid="reassign-ask-title-text">
              {{
                canDecide()
                  ? ask.askedByName + ' asks to reassign this request'
                  : 'You asked for this request to be reassigned'
              }}
            </h2>
            <p
              class="whitespace-pre-line break-words font-body text-body-md"
              [textContent]="ask.reason"
              data-testid="reassign-ask-reason-text"
            ></p>
            <p class="font-body text-body-sm tabular-nums">
              Asked {{ ask.askedAt | date: 'dd MMM yyyy, HH:mm' }}.
              {{
                canDecide()
                  ? 'It stays with them until you decide. The requester does not see this.'
                  : 'It stays with you until an Admin decides. The requester does not see this.'
              }}
            </p>
          </div>
        </div>

        @if (error(); as message) {
          <p
            role="alert"
            class="rounded-sm border border-error/30 bg-error-container px-gutter-md py-gutter-sm font-body text-body-sm text-on-error-container"
            data-testid="reassign-ask-error-text"
          >
            {{ message }}
          </p>
        }

        <div class="flex flex-wrap gap-gutter-sm">
          @if (canDecide()) {
            <button
              type="button"
              class="btn-primary"
              (click)="chooseAssignee.emit()"
              data-testid="reassign-ask-choose-btn"
            >
              <app-icon name="assignment_ind" [size]="16" />
              Choose an Assignee
            </button>
            <button
              type="button"
              class="btn-secondary"
              (click)="decline.emit()"
              data-testid="reassign-ask-decline-btn"
            >
              Leave it with {{ ask.askedByName }}
            </button>
          }
          @if (canWithdraw()) {
            <button
              type="button"
              class="btn-secondary"
              [disabled]="withdrawing()"
              (click)="withdraw()"
              data-testid="reassign-ask-withdraw-btn"
            >
              {{ withdrawing() ? 'Saving…' : 'Take it back' }}
            </button>
          }
        </div>
      </section>
    }
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReassignAskCard {
  private readonly requestsService = inject(RequestsService);
  private readonly notifier = inject(Notifier);

  readonly request = input.required<RequestDetail>();

  /** The Admin wants to give it to someone: the page takes them to the assign card. */
  readonly chooseAssignee = output<void>();
  /** The Admin leaves it where it is: the page asks for the answer. */
  readonly decline = output<void>();
  /** The request after the ask was taken back. */
  readonly done = output<RequestDetail>();
  readonly stale = output<void>();

  protected readonly canDecide = computed(() =>
    this.request().actions.includes('DeclineReassignAsk'),
  );
  protected readonly canWithdraw = computed(() =>
    this.request().actions.includes('WithdrawReassignAsk'),
  );
  protected readonly withdrawing = signal(false);
  protected readonly error = signal<string | null>(null);

  protected withdraw(): void {
    if (this.withdrawing()) {
      return;
    }

    const request = this.request();
    this.error.set(null);
    this.withdrawing.set(true);
    this.requestsService
      .withdrawReassignAsk(request.id, request.rowVersion)
      .pipe(finalize(() => this.withdrawing.set(false)))
      .subscribe({
        next: (updated) => {
          this.notifier.success('You keep this request. The Admins no longer see the question.');
          this.done.emit(updated);
        },
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          this.error.set(problem.detail ?? 'The change could not be saved.');
          if (problem.status === 409) {
            this.stale.emit();
          }
        },
      });
  }
}
