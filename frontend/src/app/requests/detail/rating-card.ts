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
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { finalize } from 'rxjs';
import { toApiProblem } from '../../core/api/api-problem';
import { applyServerErrors } from '../../core/api/apply-server-errors';
import { RequestDetail } from '../../core/api/requests.models';
import { RequestsService } from '../../core/api/requests.service';
import { visibleError } from '../../core/forms/error-text';
import { Notifier } from '../../core/ui/notifier';
import { Field } from '../../shared/ui/field';
import { STAR_PATH, Stars } from '../../shared/ui/stars';

const WORDS = ['', 'Very unhappy', 'Unhappy', 'It was fine', 'Happy', 'Very happy'];

/**
 * The satisfaction question on a resolved request. The Requester picks 1 to 5 stars with an optional comment and can change
 * it while the request stays resolved. Support and the Admin see the answer. Whether the card shows at all, and whether it
 * can be edited, comes from the API (the "Rate" action and the rating), so no rule is repeated here.
 */
@Component({
  selector: 'app-rating-card',
  imports: [DatePipe, Field, ReactiveFormsModule, Stars],
  template: `
    @if (showForm()) {
      <form
        [formGroup]="form"
        (ngSubmit)="submit()"
        novalidate
        class="card flex flex-col gap-gutter-md p-gutter-lg"
        data-testid="rating-card"
      >
        <header class="flex flex-col gap-gutter-xs border-b border-outline-variant pb-gutter-sm">
          <h2 class="font-title text-title-lg text-on-surface">
            {{ request().rating ? 'Change your rating' : 'How did we do?' }}
          </h2>
          <p class="font-body text-body-sm text-on-surface-variant">
            Your request was resolved. Tell us how it went. Support sees your answer.
          </p>
        </header>

        @if (formError(); as message) {
          <p
            class="rounded-sm border border-error/30 bg-error-container px-gutter-md py-gutter-sm font-body text-body-sm text-on-error-container"
            role="alert"
            data-testid="rating-error-text"
          >
            {{ message }}
          </p>
        }

        <fieldset class="flex flex-col gap-gutter-xs">
          <legend class="field-label">
            Your rating <span class="font-normal text-on-surface-variant">(Required)</span>
          </legend>
          <div class="flex flex-wrap items-center gap-gutter-sm">
            <div class="flex items-center gap-0.5" (mouseleave)="hover.set(0)">
              @for (position of positions; track position) {
                <label class="cursor-pointer" (mouseenter)="hover.set(position)">
                  <input
                    type="radio"
                    class="peer sr-only"
                    name="score"
                    formControlName="score"
                    (change)="hover.set(0)"
                    [value]="position"
                    [attr.aria-label]="position + (position === 1 ? ' star' : ' stars')"
                    data-testid="rating-star-radio"
                  />
                  <span
                    class="block rounded-sm p-0.5 peer-focus-visible:outline peer-focus-visible:outline-2 peer-focus-visible:outline-offset-2 peer-focus-visible:outline-primary"
                  >
                    <svg
                      viewBox="0 0 24 24"
                      width="32"
                      height="32"
                      aria-hidden="true"
                      [class]="position <= shown() ? 'text-warning' : 'text-outline-variant'"
                    >
                      <path [attr.d]="path" fill="currentColor" />
                    </svg>
                  </span>
                </label>
              }
            </div>
            <span
              class="font-label text-label-lg text-on-surface-variant"
              aria-live="polite"
              data-testid="rating-word-text"
              >{{ word() }}</span
            >
          </div>
          @if (scoreError()) {
            <span class="field-error" role="alert" data-testid="rating-score-error-text"
              >Choose a rating from 1 to 5 stars.</span
            >
          }
        </fieldset>

        <app-field
          label="Comment"
          requirement="Optional"
          [error]="visibleError(form.controls.comment, 'Comment')"
          [counter]="form.controls.comment.value.length + ' / 500'"
        >
          <textarea
            class="field-control min-h-20 resize-y"
            rows="3"
            maxlength="500"
            formControlName="comment"
            placeholder="What went well, or what could be better?"
            data-testid="rating-comment-input"
          ></textarea>
        </app-field>

        <div class="flex flex-wrap justify-end gap-gutter-sm">
          @if (request().rating) {
            <button
              type="button"
              class="btn-ghost"
              (click)="cancel()"
              [disabled]="submitting()"
              data-testid="rating-cancel-btn"
            >
              Cancel
            </button>
          }
          <button
            type="submit"
            class="btn-primary"
            [disabled]="submitting()"
            data-testid="rating-submit-btn"
          >
            {{ request().rating ? 'Update rating' : 'Send rating' }}
          </button>
        </div>
      </form>
    } @else if (request().rating; as rating) {
      <article class="card flex flex-col gap-gutter-sm p-gutter-lg" data-testid="rating-card">
        <header
          class="flex flex-wrap items-center justify-between gap-gutter-sm border-b border-outline-variant pb-gutter-sm"
        >
          <h2 class="font-title text-title-lg text-on-surface">
            {{ canRate() ? 'Your rating' : 'Requester rating' }}
          </h2>
          @if (canRate()) {
            <button
              type="button"
              class="btn-ghost"
              (click)="startEditing()"
              data-testid="rating-change-btn"
            >
              Change rating
            </button>
          }
        </header>
        <div class="flex flex-wrap items-center gap-gutter-sm">
          <app-stars [value]="rating.score" [size]="24" />
          <span class="font-label text-label-lg text-on-surface" data-testid="rating-summary-text"
            >{{ rating.score }} of 5 · {{ word(rating.score) }}</span
          >
        </div>
        @if (rating.comment) {
          <p
            class="whitespace-pre-line font-body text-body-md text-on-surface"
            [textContent]="rating.comment"
            data-testid="rating-comment-text"
          ></p>
        }
        <p class="font-body text-body-sm text-on-surface-variant">
          Rated on {{ rating.ratedAt | date: 'dd MMM yyyy, HH:mm' }}
        </p>
      </article>
    }
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RatingCard {
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly requestsService = inject(RequestsService);
  private readonly notifier = inject(Notifier);

  readonly request = input.required<RequestDetail>();
  readonly done = output<RequestDetail>();
  readonly stale = output<void>();

  protected readonly positions = [1, 2, 3, 4, 5];
  protected readonly path = STAR_PATH;
  protected readonly hover = signal(0);
  protected readonly editing = signal(false);
  protected readonly submitting = signal(false);
  protected readonly formError = signal<string | null>(null);
  protected readonly visibleError = visibleError;
  private readonly attempted = signal(false);

  protected readonly form = this.formBuilder.group({
    score: [0, [Validators.min(1), Validators.max(5)]],
    comment: ['', Validators.maxLength(500)],
  });

  protected readonly canRate = computed(() => this.request().actions.includes('Rate'));
  protected readonly showForm = computed(
    () => this.canRate() && (!this.request().rating || this.editing()),
  );

  /** The stars to fill: the one under the pointer, else the chosen one. */
  protected shown(): number {
    return this.hover() || this.form.controls.score.value;
  }

  protected word(score = this.shown()): string {
    return WORDS[score] ?? '';
  }

  protected scoreError(): boolean {
    return this.attempted() && this.form.controls.score.invalid;
  }

  protected startEditing(): void {
    const rating = this.request().rating;
    this.form.reset({ score: rating?.score ?? 0, comment: rating?.comment ?? '' });
    this.attempted.set(false);
    this.formError.set(null);
    this.editing.set(true);
  }

  protected cancel(): void {
    this.editing.set(false);
    this.formError.set(null);
  }

  protected submit(): void {
    this.attempted.set(true);
    this.formError.set(null);
    if (this.form.invalid || this.submitting()) {
      return;
    }

    const { score, comment } = this.form.getRawValue();
    this.submitting.set(true);
    this.requestsService
      .rate(this.request().id, score, comment.trim() || null)
      .pipe(finalize(() => this.submitting.set(false)))
      .subscribe({
        next: (updated) => {
          this.editing.set(false);
          this.notifier.success('Thank you. Your rating was sent to support.');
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
                : (problem.detail ?? 'The rating could not be saved.'),
          );
          if (problem.status === 409) {
            this.stale.emit();
          }
        },
      });
  }
}
