import { A11yModule } from '@angular/cdk/a11y';
import { ChangeDetectionStrategy, Component, inject, input, output, signal } from '@angular/core';
import { finalize } from 'rxjs';
import { toApiProblem } from '../../core/api/api-problem';
import { AttachmentsService } from '../../core/api/attachments.service';
import { Attachment } from '../../core/api/requests.models';
import { Icon } from '../../shared/ui/icon';

/**
 * Asks before a file is removed. Removing deletes the file for good, so the dialog says so and says what stays
 * behind: one line in the request history. A file that is already gone (someone removed it a moment ago) counts as done.
 */
@Component({
  selector: 'app-attachment-remove-dialog',
  imports: [A11yModule, Icon],
  template: `
    <div
      class="fixed inset-0 z-50 flex items-center justify-center bg-inverse-surface/40 p-gutter-md"
      data-testid="attachment-remove-backdrop"
    >
      <div
        class="card flex w-full max-w-md flex-col overflow-hidden"
        role="alertdialog"
        aria-modal="true"
        aria-labelledby="attachment-remove-title"
        aria-describedby="attachment-remove-message"
        cdkTrapFocus
        [cdkTrapFocusAutoCapture]="true"
        data-testid="attachment-remove-dialog"
      >
        <header
          class="flex items-center justify-between border-b border-outline-variant px-gutter-lg py-gutter-md"
        >
          <h2
            id="attachment-remove-title"
            class="font-title text-title-lg text-on-surface"
            data-testid="attachment-remove-title-text"
          >
            Remove this file?
          </h2>
          <button
            type="button"
            class="btn-ghost"
            (click)="close()"
            aria-label="Close"
            data-testid="attachment-remove-close-btn"
          >
            <app-icon name="close" [size]="20" />
          </button>
        </header>

        <div class="flex flex-col gap-gutter-md p-gutter-lg">
          @if (errorMessage(); as message) {
            <div
              role="alert"
              class="flex items-start gap-gutter-sm rounded-md border border-error/30 bg-error-container p-gutter-md text-on-error-container"
            >
              <app-icon name="error" [size]="20" />
              <p class="font-body text-body-md" data-testid="attachment-remove-error-text">
                {{ message }}
              </p>
            </div>
          }

          <p
            id="attachment-remove-message"
            class="font-body text-body-md text-on-surface"
            data-testid="attachment-remove-message-text"
          >
            <strong class="break-all">{{ attachment().fileName }}</strong> will be deleted for good.
            Nobody on this request will be able to open it again. The request history will say that
            it was removed.
          </p>

          <div class="flex flex-wrap justify-end gap-gutter-sm">
            <button
              type="button"
              class="btn-ghost"
              (click)="close()"
              [disabled]="working()"
              data-testid="attachment-remove-cancel-btn"
            >
              Cancel
            </button>
            <button
              type="button"
              class="btn-danger"
              (click)="confirm()"
              [disabled]="working()"
              data-testid="attachment-remove-confirm-btn"
            >
              <app-icon name="delete" [size]="18" />
              {{ working() ? 'Removing…' : 'Remove file' }}
            </button>
          </div>
        </div>
      </div>
    </div>
  `,
  host: { '(document:keydown.escape)': 'close()' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AttachmentRemoveDialog {
  private readonly service = inject(AttachmentsService);

  readonly requestId = input.required<number>();
  readonly attachment = input.required<Attachment>();

  /** The file is gone. */
  readonly done = output<void>();
  readonly closed = output<void>();

  protected readonly working = signal(false);
  protected readonly errorMessage = signal<string | null>(null);

  protected close(): void {
    if (!this.working()) {
      this.closed.emit();
    }
  }

  protected confirm(): void {
    if (this.working()) {
      return;
    }

    this.working.set(true);
    this.errorMessage.set(null);
    this.service
      .remove(this.requestId(), this.attachment().id)
      .pipe(finalize(() => this.working.set(false)))
      .subscribe({
        next: () => this.done.emit(),
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          if (problem.status === 404) {
            this.done.emit();
          } else {
            this.errorMessage.set(problem.detail ?? 'The file could not be removed.');
          }
        },
      });
  }
}
