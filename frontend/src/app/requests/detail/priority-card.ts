import { ChangeDetectionStrategy, Component, effect, inject, input, output, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { finalize } from 'rxjs';
import { toApiProblem } from '../../core/api/api-problem';
import { applyServerErrors } from '../../core/api/apply-server-errors';
import { Priority, RequestDetail } from '../../core/api/requests.models';
import { RequestsService } from '../../core/api/requests.service';
import { visibleError } from '../../core/forms/error-text';
import { formatSlaShort } from '../../core/format/duration';
import { Notifier } from '../../core/ui/notifier';
import { Field } from '../../shared/ui/field';

/**
 * "Change priority" (US-14.x). The options, their SLA targets and the lowest priority the sub-category allows
 * all come from the API, so this card never repeats a business rule.
 */
@Component({
  selector: 'app-priority-card',
  imports: [Field, ReactiveFormsModule],
  template: `
    <form [formGroup]="form" (ngSubmit)="submit()" novalidate class="card flex flex-col gap-gutter-md p-gutter-lg" data-testid="priority-card">
      <h2 class="border-b border-outline-variant pb-gutter-sm font-title text-title-lg text-on-surface">Change priority</h2>

      @if (formError(); as message) {
        <p class="rounded-sm border border-error/30 bg-error-container px-gutter-md py-gutter-sm font-body text-body-sm text-on-error-container" role="alert" data-testid="priority-error-text">
          {{ message }}
        </p>
      }

      <app-field [label]="'New priority (min: ' + request().minimumPriority + ' for ' + request().subCategory + ')'" [error]="visibleError(form.controls.priority, 'Priority')">
        <select class="field-control" formControlName="priority" data-testid="priority-select">
          @for (option of request().priorityOptions; track option.priority) {
            <option [value]="option.priority">{{ option.priority }} ({{ short(option.slaTargetMinutes) }} SLA)</option>
          }
        </select>
      </app-field>

      <app-field label="Reason for change" requirement="Required" [error]="visibleError(form.controls.reason, 'Reason')">
        <input class="field-control" type="text" maxlength="1000" formControlName="reason" placeholder="Why does the priority change?" data-testid="priority-reason-input" />
      </app-field>

      <button type="submit" class="btn-secondary w-full justify-center" [disabled]="submitting()" data-testid="priority-update-btn">
        Update priority &amp; recalculate SLA
      </button>
    </form>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PriorityCard {
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly requestsService = inject(RequestsService);
  private readonly notifier = inject(Notifier);

  readonly request = input.required<RequestDetail>();
  readonly done = output<RequestDetail>();
  readonly stale = output<void>();

  protected readonly visibleError = visibleError;
  protected readonly short = formatSlaShort;
  protected readonly submitting = signal(false);
  protected readonly formError = signal<string | null>(null);

  protected readonly form = this.formBuilder.group({
    priority: this.formBuilder.control<Priority | ''>('', Validators.required),
    reason: ['', [Validators.required, Validators.maxLength(1000)]],
  });

  constructor() {
    // Start on the first allowed option; start over when the request changes underneath.
    effect(() => {
      const options = this.request().priorityOptions;
      const current = this.form.controls.priority.value;
      if (!options.some((option) => option.priority === current)) {
        this.form.controls.priority.setValue(options[0]?.priority ?? '');
      }
    });
  }

  protected submit(): void {
    this.form.markAllAsTouched();
    if (this.form.invalid || this.submitting()) {
      return;
    }

    const request = this.request();
    const { priority, reason } = this.form.getRawValue();
    this.formError.set(null);
    this.submitting.set(true);

    this.requestsService
      .changePriority(request.id, { priority: priority as Priority, reason: reason.trim(), rowVersion: request.rowVersion })
      .pipe(finalize(() => this.submitting.set(false)))
      .subscribe({
        next: (updated) => {
          this.form.reset({ priority: '', reason: '' });
          this.notifier.success(`Priority changed to ${updated.priority}. The SLA clock was recalculated.`);
          this.done.emit(updated);
        },
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          const unmatched = applyServerErrors(this.form, problem);
          this.formError.set(unmatched.length > 0 ? unmatched.join(' ') : problem.status === 400 ? null : (problem.detail ?? 'The priority could not be changed.'));
          if (problem.status === 409) {
            this.stale.emit();
          }
        },
      });
  }
}
