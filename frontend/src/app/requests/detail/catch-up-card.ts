import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  input,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subscription, finalize } from 'rxjs';
import { CatchUpSummary } from '../../core/api/ai.models';
import { AiService } from '../../core/api/ai.service';
import { toApiProblem } from '../../core/api/api-problem';
import { Icon } from '../../shared/ui/icon';

/**
 * "Catch me up" for staff: a few plain lines on what a long conversation says. It asks only when pressed, shows where the
 * wording came from, and is thrown away as soon as the conversation or the request changes (it also says whose turn it is), so it
 * never describes a thread that moved on.
 */
@Component({
  selector: 'app-catch-up',
  imports: [Icon],
  template: `
    <div class="flex flex-col gap-gutter-sm" data-testid="catch-up-area">
      <button
        type="button"
        class="btn-secondary self-start"
        [disabled]="busy()"
        (click)="ask()"
        data-testid="catch-up-btn"
      >
        <app-icon name="auto_awesome" [size]="18" />
        {{
          busy() ? 'Reading the conversation...' : summary() ? 'Catch me up again' : 'Catch me up'
        }}
      </button>

      <div aria-live="polite" class="flex flex-col gap-gutter-sm">
        @if (note(); as message) {
          <p
            class="font-body text-body-sm text-on-surface-variant"
            data-testid="catch-up-note-text"
          >
            {{ message }}
          </p>
        }
        @if (summary(); as result) {
          <div
            class="flex flex-col gap-gutter-sm rounded-sm bg-surface-container-low px-gutter-md py-gutter-sm"
            data-testid="catch-up-summary"
          >
            <div class="flex items-start justify-between gap-gutter-sm">
              <span
                class="font-label text-label-md text-on-surface-variant"
                data-testid="catch-up-basis-text"
              >
                {{ basis() }}
              </span>
              <span
                class="rounded-sm bg-surface-container px-gutter-xs font-label text-label-md text-on-surface-variant"
                data-testid="catch-up-label-text"
                >{{ result.label }}</span
              >
            </div>
            <ul class="flex flex-col gap-gutter-xs">
              @for (line of result.lines; track $index) {
                <li class="font-body text-body-md text-on-surface" data-testid="catch-up-line-text">
                  {{ line }}
                </li>
              }
            </ul>
            <button
              type="button"
              class="btn-ghost self-start"
              (click)="dismiss()"
              data-testid="catch-up-dismiss-btn"
            >
              <app-icon name="close" [size]="16" />
              Hide
            </button>
          </div>
        }
      </div>
    </div>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CatchUpCard {
  private readonly ai = inject(AiService);
  private readonly destroyRef = inject(DestroyRef);

  readonly requestId = input.required<number>();
  /** How many messages the conversation has now. A change means the summary is out of date. */
  readonly messageCount = input.required<number>();
  /** The version of the request. A change of status or Assignee makes the summary out of date too. */
  readonly version = input<string>('');

  protected readonly busy = signal(false);
  protected readonly summary = signal<CatchUpSummary | null>(null);
  protected readonly note = signal<string | null>(null);

  protected readonly basis = computed(() => {
    const count = this.summary()?.messageCount ?? 0;
    return `Based on ${count === 1 ? 'the message' : `the last ${count} messages`}`;
  });

  private call: Subscription | null = null;

  constructor() {
    effect(() => {
      this.requestId();
      this.messageCount();
      this.version();
      untracked(() => {
        // An answer still on its way is about the conversation as it was.
        this.call?.unsubscribe();
        this.dismiss();
      });
    });
  }

  protected ask(): void {
    if (this.busy()) {
      return;
    }

    this.dismiss();
    this.busy.set(true);
    this.call = this.ai
      .catchUp(this.requestId())
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: (result) => this.summary.set(result),
        error: (error: unknown) => {
          const status = toApiProblem(error).status;
          this.note.set(
            status === 429
              ? 'You asked for summaries many times in a short while. Try again in a minute, or read the conversation below.'
              : status === 404 || status === 409
                ? 'A summary is not available for this request. Read the conversation below.'
                : 'A summary could not be made right now. You can still read the conversation below.',
          );
        },
      });
  }

  protected dismiss(): void {
    this.summary.set(null);
    this.note.set(null);
  }
}
