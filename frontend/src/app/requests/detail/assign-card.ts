import { ChangeDetectionStrategy, Component, effect, inject, input, output, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { finalize } from 'rxjs';
import { toApiProblem } from '../../core/api/api-problem';
import { applyServerErrors } from '../../core/api/apply-server-errors';
import { RequestDetail } from '../../core/api/requests.models';
import { RequestsService } from '../../core/api/requests.service';
import { visibleError } from '../../core/forms/error-text';
import { Notifier } from '../../core/ui/notifier';
import { Field } from '../../shared/ui/field';

/** An Admin gives the request to an Assignee, or moves it to another one (US-8.4). */
@Component({
  selector: 'app-assign-card',
  imports: [Field, ReactiveFormsModule],
  template: `
    <form [formGroup]="form" (ngSubmit)="submit()" novalidate class="card flex flex-col gap-gutter-md p-gutter-lg" data-testid="assign-card">
      <h2 class="border-b border-outline-variant pb-gutter-sm font-title text-title-lg text-on-surface">
        {{ request().assigneeName ? 'Reassign request' : 'Assign request' }}
      </h2>

      @if (formError(); as message) {
        <p class="rounded-sm border border-error/30 bg-error-container px-gutter-md py-gutter-sm font-body text-body-sm text-on-error-container" role="alert" data-testid="assign-error-text">
          {{ message }}
        </p>
      }

      <app-field label="Assignee" [error]="visibleError(form.controls.assigneeId, 'Assignee')" hint="An Assignee marked unavailable can still be chosen here, for example to cover absence.">
        <select class="field-control" formControlName="assigneeId" data-testid="assign-select">
          <option [ngValue]="null" disabled>Choose an Assignee</option>
          @for (option of request().assigneeOptions; track option.id) {
            <option [ngValue]="option.id" [disabled]="option.isCurrent">
              {{ option.fullName }} · {{ option.openRequests }} open{{ option.isAvailable ? '' : ' · unavailable' }}{{ option.isCurrent ? ' · current' : '' }}
            </option>
          }
        </select>
      </app-field>

      <button type="submit" class="btn-secondary w-full justify-center" [disabled]="submitting()" data-testid="assign-btn">
        {{ request().assigneeName ? 'Reassign' : 'Assign' }}
      </button>
    </form>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AssignCard {
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly requestsService = inject(RequestsService);
  private readonly notifier = inject(Notifier);

  readonly request = input.required<RequestDetail>();
  readonly done = output<RequestDetail>();
  readonly stale = output<void>();

  protected readonly visibleError = visibleError;
  protected readonly submitting = signal(false);
  protected readonly formError = signal<string | null>(null);

  protected readonly form = this.formBuilder.group({
    assigneeId: this.formBuilder.control<number | null>(null, Validators.required),
  });

  constructor() {
    // After a change the chosen person is the current one and can no longer be picked again.
    effect(() => {
      const current = this.request().assigneeOptions.find((option) => option.isCurrent)?.id;
      if (this.form.controls.assigneeId.value === current) {
        this.form.controls.assigneeId.setValue(null);
      }
    });
  }

  protected submit(): void {
    this.form.markAllAsTouched();
    const assigneeId = this.form.controls.assigneeId.value;
    if (this.form.invalid || assigneeId === null || this.submitting()) {
      return;
    }

    const request = this.request();
    this.formError.set(null);
    this.submitting.set(true);

    this.requestsService
      .assign(request.id, assigneeId, request.rowVersion)
      .pipe(finalize(() => this.submitting.set(false)))
      .subscribe({
        next: (updated) => {
          this.form.reset({ assigneeId: null });
          this.notifier.success(`The request is assigned to ${updated.assigneeName}.`);
          this.done.emit(updated);
        },
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          const unmatched = applyServerErrors(this.form, problem);
          this.formError.set(unmatched.length > 0 ? unmatched.join(' ') : problem.status === 400 ? null : (problem.detail ?? 'The request could not be assigned.'));
          if (problem.status === 409) {
            this.stale.emit();
          }
        },
      });
  }
}
