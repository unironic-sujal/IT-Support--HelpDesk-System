import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Subscription, finalize } from 'rxjs';
import { PrioritySuggestion } from '../../core/api/ai.models';
import { AiService } from '../../core/api/ai.service';
import { toApiProblem } from '../../core/api/api-problem';
import { applyServerErrors } from '../../core/api/apply-server-errors';
import { Priority, RequestDetail } from '../../core/api/requests.models';
import { RequestsService } from '../../core/api/requests.service';
import { visibleError } from '../../core/forms/error-text';
import { formatSlaShort } from '../../core/format/duration';
import { Notifier } from '../../core/ui/notifier';
import { Field } from '../../shared/ui/field';
import { Icon } from '../../shared/ui/icon';

/**
 * "Change priority" (US-14.x). The options, their SLA targets and the lowest priority the sub-category allows
 * all come from the API, so this card never repeats a business rule. The person can ask for a suggested priority
 * (US-11.5): it fills in the choice and a reason, and the person still presses the button.
 */
@Component({
  selector: 'app-priority-card',
  imports: [Field, Icon, ReactiveFormsModule],
  template: `
    <form
      [formGroup]="form"
      (ngSubmit)="submit()"
      novalidate
      class="card flex flex-col gap-gutter-md p-gutter-lg"
      data-testid="priority-card"
    >
      <h2
        class="border-b border-outline-variant pb-gutter-sm font-title text-title-lg text-on-surface"
      >
        Change priority
      </h2>

      @if (formError(); as message) {
        <p
          class="rounded-sm border border-error/30 bg-error-container px-gutter-md py-gutter-sm font-body text-body-sm text-on-error-container"
          role="alert"
          data-testid="priority-error-text"
        >
          {{ message }}
        </p>
      }

      @if (suggestionsOn()) {
        <div class="flex flex-col gap-gutter-sm" data-testid="priority-suggestion-area">
          <button
            type="button"
            class="btn-secondary w-full justify-center"
            [disabled]="suggesting()"
            (click)="suggest()"
            data-testid="priority-suggest-btn"
          >
            <app-icon name="auto_awesome" [size]="18" />
            {{
              suggesting()
                ? 'Reading the request...'
                : suggestion() || suggestionNote()
                  ? 'Suggest again'
                  : 'Suggest a priority'
            }}
          </button>

          <div aria-live="polite" class="flex flex-col gap-gutter-sm">
            @if (suggestionNote(); as note) {
              <p
                class="font-body text-body-sm text-on-surface-variant"
                data-testid="priority-suggestion-note-text"
              >
                {{ note }}
              </p>
            }
            @if (suggestion(); as result) {
              <div
                class="flex flex-col gap-gutter-sm rounded-sm bg-surface-container-low px-gutter-md py-gutter-sm"
                data-testid="priority-suggestion"
              >
                @if (result.recommended; as recommended) {
                  <div class="flex items-start justify-between gap-gutter-sm">
                    <div class="flex flex-col gap-gutter-xs">
                      <span class="font-label text-label-md text-on-surface-variant"
                        >Suggested</span
                      >
                      <span
                        class="font-label text-label-lg text-on-surface"
                        data-testid="priority-suggestion-priority-text"
                        >{{ recommended }}</span
                      >
                    </div>
                    <span
                      class="rounded-sm bg-surface-container px-gutter-xs font-label text-label-md text-on-surface-variant"
                      data-testid="priority-suggestion-label-text"
                      >{{ result.label }}</span
                    >
                  </div>
                  <ul class="flex flex-col gap-gutter-xs" data-testid="priority-suggestion-reasons">
                    @for (reason of result.reasons; track $index) {
                      <li
                        class="font-body text-body-sm text-on-surface"
                        data-testid="priority-suggestion-reason-text"
                      >
                        {{ reason }}
                      </li>
                    }
                  </ul>
                  @if (canUseSuggested()) {
                    <button
                      type="button"
                      class="btn-secondary self-start"
                      (click)="useSuggested()"
                      data-testid="priority-suggestion-use-btn"
                    >
                      <app-icon name="check" [size]="16" />
                      Use {{ recommended }}
                    </button>
                  } @else {
                    <p
                      class="font-body text-body-sm text-on-surface-variant"
                      data-testid="priority-suggestion-unavailable-text"
                    >
                      This priority cannot be chosen for this request any more.
                    </p>
                  }
                }
              </div>
            }
          </div>
        </div>
      }

      <app-field
        [label]="
          'New priority (min: ' + request().minimumPriority + ' for ' + request().subCategory + ')'
        "
        [error]="visibleError(form.controls.priority, 'Priority')"
      >
        <select class="field-control" formControlName="priority" data-testid="priority-select">
          @for (option of request().priorityOptions; track option.priority) {
            <option [value]="option.priority">
              {{ option.priority }} ({{ short(option.slaTargetMinutes) }} SLA)
            </option>
          }
        </select>
      </app-field>

      <app-field
        label="Reason for change"
        requirement="Required"
        [error]="visibleError(form.controls.reason, 'Reason')"
      >
        <input
          class="field-control"
          type="text"
          maxlength="1000"
          formControlName="reason"
          placeholder="Why does the priority change?"
          data-testid="priority-reason-input"
        />
      </app-field>

      <button
        type="submit"
        class="btn-secondary w-full justify-center"
        [disabled]="submitting()"
        data-testid="priority-update-btn"
      >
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
  private readonly ai = inject(AiService);
  private readonly notifier = inject(Notifier);
  private readonly destroyRef = inject(DestroyRef);

  readonly request = input.required<RequestDetail>();
  readonly done = output<RequestDetail>();
  readonly stale = output<void>();

  protected readonly visibleError = visibleError;
  protected readonly short = formatSlaShort;
  protected readonly submitting = signal(false);
  protected readonly formError = signal<string | null>(null);

  /** Whether the suggestion is switched on. Until the page knows, the button is not offered. */
  protected readonly suggestionsOn = signal(false);
  protected readonly suggesting = signal(false);
  protected readonly suggestion = signal<PrioritySuggestion | null>(null);
  protected readonly suggestionNote = signal<string | null>(null);

  private readonly requestVersion = computed(
    () => `${this.request().id}:${this.request().rowVersion}`,
  );

  /** The recommended priority can be chosen only while it is one of the options the API still offers. */
  protected readonly canUseSuggested = computed(() => {
    const recommended = this.suggestion()?.recommended;
    return (
      !!recommended &&
      this.request().priorityOptions.some((option) => option.priority === recommended)
    );
  });

  protected readonly form = this.formBuilder.group({
    priority: this.formBuilder.control<Priority | ''>('', Validators.required),
    reason: ['', [Validators.required, Validators.maxLength(1000)]],
  });

  private suggestionCall: Subscription | null = null;

  constructor() {
    this.ai
      .features()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (features) => this.suggestionsOn.set(features.workbench),
        error: () => undefined,
      });

    // Start on the first allowed option; start over when the request changes underneath.
    effect(() => {
      const options = this.request().priorityOptions;
      const current = this.form.controls.priority.value;
      if (!options.some((option) => option.priority === current)) {
        this.form.controls.priority.setValue(options[0]?.priority ?? '');
      }
    });

    // A suggestion is about one request at one moment: another request, or a change to this one, makes it stale.
    effect(() => {
      this.requestVersion();
      untracked(() => {
        // So is an answer that is still on its way.
        this.suggestionCall?.unsubscribe();
        this.clearSuggestion();
      });
    });
  }

  /** Asks for a suggestion. A failure says so and leaves the form as it is, which always works. */
  protected suggest(): void {
    if (this.suggesting()) {
      return;
    }

    this.clearSuggestion();
    this.suggesting.set(true);
    this.suggestionCall = this.ai
      .prioritySuggestion(this.request().id)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.suggesting.set(false)),
      )
      .subscribe({
        next: (result) => {
          if (result.recommended === null) {
            this.suggestionNote.set(
              result.note ?? 'Nothing in the request suggests a different priority.',
            );
          } else {
            this.suggestion.set(result);
          }
        },
        error: (error: unknown) => {
          const status = toApiProblem(error).status;
          this.suggestionNote.set(
            status === 429
              ? 'You asked for suggestions many times in a short while. Try again in a minute, or choose a priority yourself.'
              : status === 404 || status === 409
                ? 'A suggestion is not available for this request. Choose a priority yourself.'
                : 'A suggestion could not be made right now. You can still choose a priority yourself.',
          );
        },
      });
  }

  /** Puts the suggested priority and its reasons in the form. The person still presses the button. */
  protected useSuggested(): void {
    const current = this.suggestion();
    if (!current?.recommended || !this.canUseSuggested()) {
      return;
    }

    this.form.controls.priority.setValue(current.recommended);
    if (this.form.controls.reason.value.trim() === '') {
      // The first reason says where the sub-category starts; the rest say what the request showed.
      this.form.controls.reason.setValue(current.reasons.slice(1).join(' ').slice(0, 1000));
    }
  }

  private clearSuggestion(): void {
    this.suggestion.set(null);
    this.suggestionNote.set(null);
  }

  protected submit(): void {
    this.form.markAllAsTouched();
    if (this.form.invalid || this.submitting()) {
      return;
    }

    const request = this.request();
    const { priority, reason } = this.form.getRawValue();
    // The use of a suggestion is counted only when the person chose the priority it recommended.
    const current = this.suggestion();
    const suggestionId = current && current.recommended === priority ? current.interactionId : null;
    this.formError.set(null);
    this.submitting.set(true);

    this.requestsService
      .changePriority(request.id, {
        priority: priority as Priority,
        reason: reason.trim(),
        rowVersion: request.rowVersion,
        ...(suggestionId === null ? {} : { suggestionInteractionId: suggestionId }),
      })
      .pipe(finalize(() => this.submitting.set(false)))
      .subscribe({
        next: (updated) => {
          this.form.reset({ priority: '', reason: '' });
          this.clearSuggestion();
          this.notifier.success(
            `Priority changed to ${updated.priority}. The SLA clock was recalculated.`,
          );
          this.done.emit(updated);
        },
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          const unmatched = applyServerErrors(this.form, problem);
          this.formError.set(
            unmatched.length > 0
              ? unmatched.join(' ')
              : problem.status === 400
                ? null
                : (problem.detail ?? 'The priority could not be changed.'),
          );
          if (problem.status === 409) {
            this.stale.emit();
          }
        },
      });
  }
}
