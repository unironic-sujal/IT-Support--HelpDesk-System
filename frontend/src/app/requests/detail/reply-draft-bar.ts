import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Subscription, finalize } from 'rxjs';
import { ReplyDraft } from '../../core/api/ai.models';
import { AiService } from '../../core/api/ai.service';
import { toApiProblem } from '../../core/api/api-problem';
import { Icon } from '../../shared/ui/icon';

const MAX_HINT = 300;

/**
 * "Draft a reply" for staff: an optional few words on what the reply should say, and a draft that is handed to the reply box.
 * Nothing is posted from here. The box is the parent's, so the draft is given back to it and the person reads it, changes it and
 * posts it as any other reply.
 */
@Component({
  selector: 'app-reply-draft-bar',
  imports: [FormsModule, Icon],
  template: `
    <div class="flex flex-col gap-gutter-sm" data-testid="reply-draft-area">
      <button
        type="button"
        class="btn-ghost self-start"
        [attr.aria-expanded]="open()"
        (click)="open.set(!open())"
        data-testid="reply-draft-toggle-btn"
      >
        <app-icon name="auto_awesome" [size]="18" />
        Draft a reply
      </button>

      @if (open()) {
        <div
          class="flex flex-col gap-gutter-sm rounded-sm bg-surface-container-low px-gutter-md py-gutter-sm"
          data-testid="reply-draft-panel"
        >
          <label class="flex flex-col gap-gutter-xs">
            <span class="field-label">What should the reply say? (optional)</span>
            <input
              class="field-control"
              type="text"
              [maxlength]="maxHint"
              [(ngModel)]="hint"
              [ngModelOptions]="{ standalone: true }"
              placeholder="For example: ask them to restart and tell us what they see"
              data-testid="reply-draft-hint-input"
            />
          </label>
          <p class="font-body text-body-sm text-on-surface-variant">
            The draft uses only what the requester can see, and where the request stands. Internal
            notes are never used.
          </p>
          @if (blocked()) {
            <p
              class="font-body text-body-sm text-on-surface-variant"
              data-testid="reply-draft-blocked-text"
            >
              Clear the reply box first. A draft would replace what you have written.
            </p>
          }
          @if (note(); as message) {
            <p
              class="font-body text-body-sm text-on-surface-variant"
              role="status"
              data-testid="reply-draft-note-text"
            >
              {{ message }}
            </p>
          }
          <button
            type="button"
            class="btn-secondary self-start"
            [disabled]="busy() || blocked()"
            (click)="write()"
            data-testid="reply-draft-write-btn"
          >
            {{ busy() ? 'Writing the draft...' : 'Write the draft' }}
          </button>
        </div>
      }
    </div>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReplyDraftBar {
  private readonly ai = inject(AiService);
  private readonly destroyRef = inject(DestroyRef);

  readonly requestId = input.required<number>();
  /** True while the reply box holds the person's own words, which a draft would overwrite. */
  readonly blocked = input(false);
  readonly drafted = output<ReplyDraft>();

  protected readonly maxHint = MAX_HINT;
  protected readonly open = signal(false);
  protected readonly busy = signal(false);
  protected readonly note = signal<string | null>(null);
  protected hint = '';

  private call: Subscription | null = null;

  constructor() {
    // Another request: what was asked for the last one is not wanted here.
    effect(() => {
      this.requestId();
      untracked(() => {
        this.call?.unsubscribe();
        this.note.set(null);
        this.open.set(false);
        this.hint = '';
      });
    });
  }

  protected write(): void {
    if (this.busy() || this.blocked()) {
      return;
    }

    this.note.set(null);
    this.busy.set(true);
    const hint = this.hint.trim();
    this.call = this.ai
      .replyDraft(this.requestId(), hint.length > 0 ? hint : null)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: (draft) => {
          // The person started to write while the draft was on its way: their words stay.
          if (this.blocked()) {
            this.note.set(
              'You started to write, so the draft was left out. Clear the reply box and ask again.',
            );
            return;
          }

          this.drafted.emit(draft);
          this.open.set(false);
        },
        error: (error: unknown) => {
          const status = toApiProblem(error).status;
          this.note.set(
            status === 429
              ? 'You asked for drafts many times in a short while. Try again in a minute, or write the reply yourself.'
              : status === 404 || status === 409
                ? 'A draft is not available for this request. Write the reply yourself.'
                : 'A draft could not be made right now. You can still write the reply yourself.',
          );
        },
      });
  }
}
