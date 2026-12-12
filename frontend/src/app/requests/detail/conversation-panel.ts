import { DatePipe } from '@angular/common';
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
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { finalize } from 'rxjs';
import { toApiProblem } from '../../core/api/api-problem';
import { RequestComment, RequestDetail } from '../../core/api/requests.models';
import { RequestsService } from '../../core/api/requests.service';
import { Avatar } from '../../shared/ui/avatar';
import { Badge } from '../../shared/ui/badge';
import { Icon } from '../../shared/ui/icon';

const POLL_MS = 30_000;

/**
 * The conversation on a request: public replies everyone can see, and internal notes only support staff see.
 * New comments from the other side appear without a reload (a quiet refresh every 30 seconds).
 */
@Component({
  selector: 'app-conversation-panel',
  imports: [Avatar, Badge, DatePipe, Icon, ReactiveFormsModule],
  template: `
    <article
      class="card flex flex-col gap-gutter-lg p-gutter-xl"
      data-testid="request-conversation-card"
    >
      <header
        class="flex flex-wrap items-center justify-between gap-gutter-sm border-b border-outline-variant pb-gutter-sm"
      >
        <h2 class="font-title text-title-lg text-on-surface">
          {{ canNote() ? 'Conversation & Internal Notes' : 'Conversation' }}
        </h2>
        <span class="font-body text-body-sm text-on-surface-variant">
          {{
            canNote()
              ? 'Public replies are visible to the requester'
              : 'Visible to you and support staff'
          }}
        </span>
      </header>

      @if (loadError(); as message) {
        <p
          class="rounded-sm border border-error/30 bg-error-container px-gutter-md py-gutter-sm font-body text-body-sm text-on-error-container"
          role="alert"
          data-testid="comment-load-error-text"
        >
          {{ message }}
        </p>
      }

      <ol class="flex flex-col gap-gutter-md" data-testid="comment-list">
        @for (comment of comments(); track comment.id) {
          <li
            class="flex items-start gap-gutter-sm rounded-md border p-gutter-md"
            [class]="
              comment.isInternal
                ? 'border-warning/30 bg-warning-container'
                : 'border-transparent bg-surface-container-low'
            "
            data-testid="comment-item"
          >
            <app-avatar [name]="comment.authorName" />
            <div class="flex min-w-0 flex-1 flex-col gap-gutter-xs">
              <div class="flex flex-wrap items-center gap-gutter-sm">
                <span
                  class="font-label text-label-lg text-on-surface"
                  data-testid="comment-author-text"
                  >{{ comment.authorName }}</span
                >
                <app-badge [tone]="comment.isInternal ? 'warning' : roleTone(comment)">
                  @if (comment.isInternal) {
                    <app-icon name="lock" [size]="12" class="mr-1" />
                    <span data-testid="comment-internal-chip">Internal note</span>
                  } @else {
                    <span data-testid="comment-role-chip">{{ comment.authorRole }}</span>
                  }
                </app-badge>
                <span class="ml-auto font-body text-body-sm text-on-surface-variant tabular-nums">{{
                  comment.createdAt | date: 'dd MMM, HH:mm'
                }}</span>
              </div>
              <p
                class="whitespace-pre-line break-words font-body text-body-md text-on-surface"
                data-testid="comment-body-text"
              >
                {{ comment.body }}
              </p>
            </div>
          </li>
        } @empty {
          @if (!loading()) {
            <li
              class="py-gutter-md text-center font-body text-body-md text-on-surface-variant"
              data-testid="comment-empty-text"
            >
              No replies yet.
              {{
                canNote()
                  ? 'Ask the requester a question or leave a note for the team.'
                  : 'Support will reply here.'
              }}
            </li>
          }
        }
      </ol>

      @if (!canComment()) {
        <p
          class="flex items-start gap-gutter-xs border-t border-outline-variant pt-gutter-md font-body text-body-sm text-on-surface-variant"
          data-testid="comment-readonly-text"
        >
          <app-icon name="info" [size]="16" class="mt-px shrink-0" />
          You can read this conversation, but only the requester and support can reply.
        </p>
      } @else {
        <form
          [formGroup]="form"
          (ngSubmit)="post()"
          novalidate
          class="flex flex-col gap-gutter-sm border-t border-outline-variant pt-gutter-md"
        >
          @if (canNote()) {
            <div class="flex gap-gutter-xs" role="tablist" aria-label="Kind of comment">
              <button
                type="button"
                role="tab"
                class="rounded-sm px-gutter-md py-gutter-xs font-label text-label-lg"
                [class]="
                  !internal()
                    ? 'bg-surface-variant text-primary'
                    : 'text-on-surface-variant hover:bg-surface-container'
                "
                [attr.aria-selected]="!internal()"
                (click)="internal.set(false)"
                data-testid="comment-public-tab-btn"
              >
                Public reply
              </button>
              <button
                type="button"
                role="tab"
                class="inline-flex items-center gap-gutter-xs rounded-sm px-gutter-md py-gutter-xs font-label text-label-lg"
                [class]="
                  internal()
                    ? 'bg-warning-container text-on-warning-container'
                    : 'text-on-surface-variant hover:bg-surface-container'
                "
                [attr.aria-selected]="internal()"
                (click)="internal.set(true)"
                data-testid="comment-internal-tab-btn"
              >
                <app-icon name="lock" [size]="14" />
                Internal note
              </button>
            </div>
          }

          <label class="flex flex-col gap-gutter-xs">
            <span class="field-label">{{ composerLabel() }}</span>
            <textarea
              class="field-control min-h-24 resize-y"
              [class.border-warning]="internal()"
              rows="3"
              maxlength="2000"
              formControlName="body"
              [placeholder]="composerPlaceholder()"
              data-testid="comment-input"
            ></textarea>
          </label>

          <p class="flex items-start gap-gutter-xs font-body text-body-sm text-on-surface-variant">
            <app-icon name="info" [size]="16" class="mt-px shrink-0" />
            Never write passwords, keys or other secrets here.
          </p>

          @if (postError(); as message) {
            <p
              class="font-body text-body-sm text-error"
              role="alert"
              data-testid="comment-error-text"
            >
              {{ message }}
            </p>
          }

          <div class="flex items-center justify-between gap-gutter-sm">
            <span class="font-body text-body-sm tabular-nums text-on-surface-variant"
              >{{ form.controls.body.value.length }} / 2000</span
            >
            <button
              type="submit"
              class="btn-primary"
              [disabled]="posting()"
              data-testid="post-comment-btn"
            >
              <app-icon name="send" [size]="16" class="icon-nudge" />
              {{ postLabel() }}
            </button>
          </div>
        </form>
      }
    </article>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ConversationPanel {
  private readonly requestsService = inject(RequestsService);
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly destroyRef = inject(DestroyRef);

  readonly request = input.required<RequestDetail>();
  /** Change this to make the panel fetch again, for example after a status change added a comment. */
  readonly refreshKey = input(0);

  protected readonly comments = signal<RequestComment[]>([]);
  protected readonly loading = signal(true);
  protected readonly loadError = signal<string | null>(null);
  protected readonly posting = signal(false);
  protected readonly postError = signal<string | null>(null);

  /** True while the composer writes an internal note instead of a public reply. */
  protected readonly internal = signal(false);
  protected readonly canComment = computed(() => this.request().actions.includes('Comment'));
  protected readonly canNote = computed(() => this.request().actions.includes('AddInternalNote'));

  protected readonly form = this.formBuilder.group({
    body: ['', [Validators.required, Validators.maxLength(2000)]],
  });

  protected readonly composerLabel = computed(() =>
    this.internal() ? 'Internal note' : this.canNote() ? 'Public reply' : 'Add a reply',
  );
  protected readonly composerPlaceholder = computed(() =>
    this.internal()
      ? 'Only support staff can see this note.'
      : this.canNote()
        ? 'Write a reply the requester will see.'
        : 'Write your reply to support.',
  );
  protected readonly postLabel = computed(() =>
    this.internal() ? 'Save internal note' : this.canNote() ? 'Post public reply' : 'Post reply',
  );

  constructor() {
    effect(() => {
      const id = this.request().id;
      this.refreshKey();
      untracked(() => this.load(id, true));
    });

    const timer = setInterval(() => {
      if (typeof document === 'undefined' || document.visibilityState === 'visible') {
        this.load(this.request().id, false);
      }
    }, POLL_MS);
    this.destroyRef.onDestroy(() => clearInterval(timer));
  }

  protected roleTone(comment: RequestComment): 'info' | 'primary' | 'neutral' {
    return comment.authorRole === 'Requester'
      ? 'neutral'
      : comment.authorRole === 'Assignee'
        ? 'info'
        : 'primary';
  }

  protected post(): void {
    const body = this.form.controls.body.value.trim();
    if (!body) {
      this.form.controls.body.markAsTouched();
      this.postError.set('Write a comment first.');
      return;
    }
    if (this.posting()) {
      return;
    }

    this.postError.set(null);
    this.posting.set(true);
    this.requestsService
      .addComment(this.request().id, body, this.canNote() && this.internal())
      .pipe(finalize(() => this.posting.set(false)))
      .subscribe({
        next: (comment) => {
          this.comments.update((list) =>
            list.some((item) => item.id === comment.id) ? list : [...list, comment],
          );
          this.form.controls.body.reset('');
        },
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          this.postError.set(
            problem.errors?.['body']?.join(' ') ??
              problem.detail ??
              'The comment could not be posted.',
          );
        },
      });
  }

  private load(id: number, initial: boolean): void {
    if (initial) {
      this.loading.set(true);
    }

    this.requestsService
      .getComments(id)
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: (list) => {
          this.loadError.set(null);
          this.comments.set(list);
        },
        error: (error: unknown) => {
          if (initial) {
            this.loadError.set(
              toApiProblem(error).detail ?? 'The conversation could not be loaded.',
            );
          }
        },
      });
  }
}
