import { A11yModule } from '@angular/cdk/a11y';
import { ChangeDetectionStrategy, Component, OnInit, inject, input, output, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { finalize } from 'rxjs';
import { toApiProblem } from '../../core/api/api-problem';
import { applyServerErrors } from '../../core/api/apply-server-errors';
import { CategoryRecord } from '../../core/api/catalog-admin.models';
import { CatalogAdminService } from '../../core/api/catalog-admin.service';
import { visibleError } from '../../core/forms/error-text';
import { notBlank } from '../../core/forms/not-blank';
import { Field } from '../../shared/ui/field';
import { Icon } from '../../shared/ui/icon';

/** Edits the category's name and description, and switches it on or off (US-3.3). */
@Component({
  selector: 'app-category-dialog',
  imports: [A11yModule, Field, Icon, ReactiveFormsModule],
  template: `
    <div class="fixed inset-0 z-50 flex items-center justify-center bg-inverse-surface/40 p-gutter-md" data-testid="category-form-backdrop">
      <div
        class="card flex max-h-[92vh] w-full max-w-lg flex-col overflow-hidden"
        role="dialog"
        aria-modal="true"
        aria-labelledby="category-form-title"
        cdkTrapFocus
        [cdkTrapFocusAutoCapture]="true"
        data-testid="category-form-dialog"
      >
        <header class="flex items-center justify-between border-b border-outline-variant px-gutter-lg py-gutter-md">
          <h2 id="category-form-title" class="font-title text-title-lg text-on-surface">Edit category</h2>
          <button type="button" class="btn-ghost" (click)="close()" aria-label="Close" data-testid="category-form-close-btn"><app-icon name="close" [size]="20" /></button>
        </header>

        <form class="flex flex-col gap-gutter-md overflow-y-auto p-gutter-lg" [formGroup]="form" (ngSubmit)="submit()" novalidate>
          @if (formError(); as message) {
            <div role="alert" class="flex items-start gap-gutter-sm rounded-md border border-error/30 bg-error-container p-gutter-md text-on-error-container">
              <app-icon name="error" [size]="20" />
              <p class="font-body text-body-md" data-testid="category-form-error-text">{{ message }}</p>
            </div>
          }

          <app-field label="Name" [error]="visibleError(form.controls.name, 'Name')" hint="Requesters see this name when they raise a request.">
            <input class="field-control" formControlName="name" autocomplete="off" maxlength="100" data-testid="category-form-name-input" />
          </app-field>

          <app-field label="Description" [error]="visibleError(form.controls.description, 'Description')">
            <textarea class="field-control min-h-[88px] resize-y" formControlName="description" rows="3" maxlength="500" data-testid="category-form-description-input"></textarea>
          </app-field>

          <div class="flex flex-col gap-gutter-xs">
            <label class="flex items-start gap-gutter-sm">
              <input type="checkbox" class="mt-1 rounded-[4px] border-outline-variant text-primary focus:ring-primary" formControlName="isActive" data-testid="category-form-active-checkbox" />
              <span class="flex flex-col">
                <span class="font-label text-label-lg text-on-surface">Active</span>
                <span class="font-body text-body-sm text-on-surface-variant">
                  The category can only be deactivated when none of its sub-categories is active.
                  @if (category().activeSubCategoryCount > 0) {
                    It has {{ category().activeSubCategoryCount }} active now.
                  }
                </span>
              </span>
            </label>
            @if (visibleError(form.controls.isActive, 'Active'); as message) {
              <p class="field-error" role="alert" data-testid="category-form-active-error-text">
                <app-icon name="error" [size]="16" class="mt-px" />
                <span>{{ message }}</span>
              </p>
            }
          </div>

          <div class="flex flex-wrap justify-end gap-gutter-sm">
            <button type="button" class="btn-ghost" (click)="close()" [disabled]="saving()" data-testid="category-form-cancel-btn">Cancel</button>
            <button type="submit" class="btn-primary" [disabled]="saving()" data-testid="category-form-submit-btn">
              <app-icon name="save" [size]="18" />
              {{ saving() ? 'Saving…' : 'Save changes' }}
            </button>
          </div>
        </form>
      </div>
    </div>
  `,
  host: { '(document:keydown.escape)': 'close()' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CategoryDialog implements OnInit {
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly catalog = inject(CatalogAdminService);

  readonly category = input.required<CategoryRecord>();

  readonly saved = output<CategoryRecord>();
  readonly closed = output<void>();

  protected readonly visibleError = visibleError;
  protected readonly saving = signal(false);
  protected readonly formError = signal<string | null>(null);

  protected readonly form = this.formBuilder.group({
    name: ['', [Validators.required, notBlank, Validators.minLength(2), Validators.maxLength(100)]],
    description: ['', [Validators.required, notBlank, Validators.maxLength(500)]],
    isActive: [true],
  });

  ngOnInit(): void {
    const category = this.category();
    this.form.patchValue({ name: category.name, description: category.description, isActive: category.isActive });
  }

  protected close(): void {
    if (!this.saving()) {
      this.closed.emit();
    }
  }

  protected submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    this.saving.set(true);
    this.formError.set(null);
    this.catalog
      .updateCategory({ name: value.name.trim(), description: value.description.trim(), isActive: value.isActive })
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe({
        next: (saved) => this.saved.emit(saved),
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          const unmatched = applyServerErrors(this.form, problem);
          const hasFieldErrors = Object.keys(problem.errors ?? {}).length > unmatched.length;
          this.formError.set(unmatched[0] ?? (hasFieldErrors ? null : (problem.detail ?? 'The category could not be saved.')));
        },
      });
  }
}
