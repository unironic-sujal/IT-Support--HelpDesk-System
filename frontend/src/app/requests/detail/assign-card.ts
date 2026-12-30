import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Subscription, finalize } from 'rxjs';
import { AssigneeSuggestions } from '../../core/api/ai.models';
import { AiService } from '../../core/api/ai.service';
import { toApiProblem } from '../../core/api/api-problem';
import { applyServerErrors } from '../../core/api/apply-server-errors';
import { RequestDetail } from '../../core/api/requests.models';
import { RequestsService } from '../../core/api/requests.service';
import { visibleError } from '../../core/forms/error-text';
import { Notifier } from '../../core/ui/notifier';
import { Field } from '../../shared/ui/field';
import { Icon } from '../../shared/ui/icon';

/**
 * An Admin gives the request to an Assignee, or moves it to another one (US-8.4). The Admin can ask for a suggestion: a ranked
 * list with one pick and the numbers behind it. The suggestion only fills in the list; the Admin still presses Assign.
 */
@Component({
  selector: 'app-assign-card',
  imports: [Field, Icon, ReactiveFormsModule],
  templateUrl: './assign-card.html',
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AssignCard {
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly requestsService = inject(RequestsService);
  private readonly ai = inject(AiService);
  private readonly notifier = inject(Notifier);
  private readonly destroyRef = inject(DestroyRef);

  readonly request = input.required<RequestDetail>();
  readonly done = output<RequestDetail>();
  readonly stale = output<void>();

  private readonly select = viewChild<ElementRef<HTMLSelectElement>>('assigneeSelect');

  protected readonly visibleError = visibleError;
  protected readonly submitting = signal(false);
  protected readonly formError = signal<string | null>(null);

  /** Whether the suggestion is switched on. Until the page knows, the button is not offered. */
  protected readonly suggestionsOn = signal(false);
  protected readonly suggesting = signal(false);
  protected readonly suggestion = signal<AssigneeSuggestions | null>(null);
  protected readonly suggestionNote = signal<string | null>(null);
  protected readonly showNumbers = signal(false);

  private readonly requestVersion = computed(
    () => `${this.request().id}:${this.request().rowVersion}`,
  );

  protected readonly form = this.formBuilder.group({
    assigneeId: this.formBuilder.control<number | null>(null, Validators.required),
  });

  private suggestionCall: Subscription | null = null;

  constructor() {
    this.ai
      .features()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (features) => this.suggestionsOn.set(features.assigneeSuggestion),
        error: () => undefined,
      });

    // After a change the chosen person is the current one and can no longer be picked again.
    effect(() => {
      const current = this.request().assigneeOptions.find((option) => option.isCurrent)?.id;
      if (this.form.controls.assigneeId.value === current) {
        this.form.controls.assigneeId.setValue(null);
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

  /** Brings the list of Assignees into view, ready to choose from. */
  focusList(): void {
    const list = this.select()?.nativeElement;
    list?.scrollIntoView({ block: 'center' });
    list?.focus({ preventScroll: true });
  }

  /** Asks for a suggestion. A failure says so and leaves the list to choose from, which always works. */
  protected suggest(): void {
    if (this.suggesting()) {
      return;
    }

    this.clearSuggestion();
    this.suggesting.set(true);
    this.suggestionCall = this.ai
      .assigneeSuggestions(this.request().id)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.suggesting.set(false)),
      )
      .subscribe({
        next: (result) => this.suggestion.set(result),
        error: (error: unknown) => {
          const status = toApiProblem(error).status;
          this.suggestionNote.set(
            status === 429
              ? 'You asked for suggestions many times in a short while. Try again in a minute, or choose from the list.'
              : status === 404 || status === 409
                ? 'A suggestion is not available for this request. Choose from the list.'
                : 'A suggestion could not be made right now. You can still choose from the list.',
          );
        },
      });
  }

  /** Puts the suggested person in the list. The Admin still presses the button. */
  protected chooseSuggested(): void {
    const id = this.suggestion()?.recommendedAssigneeId;
    if (id !== null && id !== undefined) {
      this.form.controls.assigneeId.setValue(id);
    }
  }

  protected toggleNumbers(): void {
    this.showNumbers.update((shown) => !shown);
  }

  protected recommended() {
    const current = this.suggestion();
    return (
      current?.candidates.find((item) => item.assigneeId === current.recommendedAssigneeId) ?? null
    );
  }

  protected isSuggested(assigneeId: number): boolean {
    return this.suggestion()?.recommendedAssigneeId === assigneeId;
  }

  protected rating(average: number | null): string {
    return average === null ? '–' : average.toFixed(1);
  }

  private clearSuggestion(): void {
    this.suggestion.set(null);
    this.suggestionNote.set(null);
    this.showNumbers.set(false);
  }

  protected submit(): void {
    this.form.markAllAsTouched();
    const assigneeId = this.form.controls.assigneeId.value;
    if (this.form.invalid || assigneeId === null || this.submitting()) {
      return;
    }

    const request = this.request();
    // The use of a suggestion is counted only when the Admin gave the request to the person it picked.
    const current = this.suggestion();
    const suggestionId =
      current && current.recommendedAssigneeId === assigneeId ? current.interactionId : null;
    this.formError.set(null);
    this.submitting.set(true);

    this.requestsService
      .assign(request.id, assigneeId, request.rowVersion, suggestionId)
      .pipe(finalize(() => this.submitting.set(false)))
      .subscribe({
        next: (updated) => {
          this.form.reset({ assigneeId: null });
          this.clearSuggestion();
          this.notifier.success(`The request is assigned to ${updated.assigneeName}.`);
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
                : (problem.detail ?? 'The request could not be assigned.'),
          );
          if (problem.status === 409) {
            this.stale.emit();
          }
        },
      });
  }
}
