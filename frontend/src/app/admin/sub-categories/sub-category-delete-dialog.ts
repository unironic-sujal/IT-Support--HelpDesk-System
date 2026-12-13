import { A11yModule } from '@angular/cdk/a11y';
import { ChangeDetectionStrategy, Component, inject, input, output, signal } from '@angular/core';
import { finalize } from 'rxjs';
import { toApiProblem } from '../../core/api/api-problem';
import { AdminSubCategory, DeleteSubCategoryResult } from '../../core/api/catalog-admin.models';
import { CatalogAdminService } from '../../core/api/catalog-admin.service';
import { Icon } from '../../shared/ui/icon';

/**
 * Asks before a sub-category is deleted. When requests use it the answer is "deactivate", never a real delete,
 * so the dialog says which of the two will happen (US-3.2 AC2).
 */
@Component({
  selector: 'app-sub-category-delete-dialog',
  imports: [A11yModule, Icon],
  template: `
    <div class="fixed inset-0 z-50 flex items-center justify-center bg-inverse-surface/40 p-gutter-md" data-testid="subcat-delete-backdrop">
      <div
        class="card flex w-full max-w-md flex-col overflow-hidden"
        role="alertdialog"
        aria-modal="true"
        aria-labelledby="subcat-delete-title"
        aria-describedby="subcat-delete-message"
        cdkTrapFocus
        [cdkTrapFocusAutoCapture]="true"
        data-testid="subcat-delete-dialog"
      >
        <header class="flex items-center justify-between border-b border-outline-variant px-gutter-lg py-gutter-md">
          <h2 id="subcat-delete-title" class="font-title text-title-lg text-on-surface" data-testid="subcat-delete-title-text">
            {{ used() ? 'Deactivate sub-category' : 'Delete sub-category' }}
          </h2>
          <button type="button" class="btn-ghost" (click)="close()" aria-label="Close" data-testid="subcat-delete-close-btn"><app-icon name="close" [size]="20" /></button>
        </header>

        <div class="flex flex-col gap-gutter-md p-gutter-lg">
          @if (errorMessage(); as message) {
            <div role="alert" class="flex items-start gap-gutter-sm rounded-md border border-error/30 bg-error-container p-gutter-md text-on-error-container">
              <app-icon name="error" [size]="20" />
              <p class="font-body text-body-md" data-testid="subcat-delete-error-text">{{ message }}</p>
            </div>
          }

          <p id="subcat-delete-message" class="font-body text-body-md text-on-surface" data-testid="subcat-delete-message-text">
            @if (used()) {
              {{ subCategory().requestCount }} {{ subCategory().requestCount === 1 ? 'request uses' : 'requests use' }} <strong>{{ subCategory().name }}</strong>, so it cannot be deleted.
              It will be deactivated instead: Requesters can no longer pick it, and it stays visible on the requests that already use it.
            } @else {
              <strong>{{ subCategory().name }}</strong> will be deleted for good. No request uses it, and its Assignee links are removed.
            }
          </p>

          <div class="flex flex-wrap justify-end gap-gutter-sm">
            <button type="button" class="btn-ghost" (click)="close()" [disabled]="working()" data-testid="subcat-delete-cancel-btn">Cancel</button>
            <button type="button" [class]="used() ? 'btn-primary' : 'btn-danger'" (click)="confirm()" [disabled]="working()" data-testid="subcat-delete-confirm-btn">
              <app-icon [name]="used() ? 'pause_circle' : 'delete'" [size]="18" />
              {{ working() ? 'Working…' : used() ? 'Deactivate' : 'Delete' }}
            </button>
          </div>
        </div>
      </div>
    </div>
  `,
  host: { '(document:keydown.escape)': 'close()' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SubCategoryDeleteDialog {
  private readonly catalog = inject(CatalogAdminService);

  readonly subCategory = input.required<AdminSubCategory>();

  readonly done = output<DeleteSubCategoryResult>();
  readonly closed = output<void>();

  protected readonly working = signal(false);
  protected readonly errorMessage = signal<string | null>(null);

  protected used(): boolean {
    return this.subCategory().requestCount > 0;
  }

  protected close(): void {
    if (!this.working()) {
      this.closed.emit();
    }
  }

  protected confirm(): void {
    this.working.set(true);
    this.errorMessage.set(null);
    this.catalog
      .remove(this.subCategory().id)
      .pipe(finalize(() => this.working.set(false)))
      .subscribe({
        next: (result) => this.done.emit(result),
        error: (error: unknown) => this.errorMessage.set(toApiProblem(error).detail ?? 'The sub-category could not be removed.'),
      });
  }
}
