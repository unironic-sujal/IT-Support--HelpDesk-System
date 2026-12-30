import { DatePipe } from '@angular/common';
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
import { finalize } from 'rxjs';
import { ReplyDraft } from '../../core/api/ai.models';
import { AiService } from '../../core/api/ai.service';
import { toApiProblem } from '../../core/api/api-problem';
import { AuthService } from '../../core/auth/auth.service';
import {
  CommentKind,
  HOLD_REASON_LABEL,
  RequestComment,
  RequestDetail,
} from '../../core/api/requests.models';
import { RequestsService } from '../../core/api/requests.service';
import { Avatar } from '../../shared/ui/avatar';
import { Badge } from '../../shared/ui/badge';
import { Icon } from '../../shared/ui/icon';
import { IconName } from '../../shared/ui/icon-names';
import { CatchUpCard } from './catch-up-card';
import { MessageEntry, buildThread } from './conversation-thread';
import { ReplyDraftBar } from './reply-draft-bar';

/** A thread this short is quicker to read than to summarise. */
const CATCH_UP_FROM = 3;
const POLL_MS = 30_000;

type EventKind = Exclude<CommentKind, 'Reply'>;

/** How a status change that came with words looks in the thread. */
const EVENT_LOOK: Record<
  EventKind,
  { icon: IconName; verb: string; bar: string; circle: string }
> = {
  OnHold: {
    icon: 'pause_circle',
    verb: 'put this request on hold',
    bar: 'bg-warning',
    circle: 'bg-warning-container text-on-warning-container',
  },
  Resolution: {
    icon: 'task_alt',
    verb: 'resolved this request',
    bar: 'bg-success',
    circle: 'bg-success-container text-on-success-container',
  },
  Rejection: {
    icon: 'cancel',
    verb: 'rejected this request',
    bar: 'bg-error',
    circle: 'bg-error-container text-on-error-container',
  },
  Approval: {
    icon: 'check_circle',
    verb: 'approved this request',
    bar: 'bg-success',
    circle: 'bg-success-container text-on-success-container',
  },
  Reopening: {
    icon: 'refresh',
    verb: 'reopened this request',
    bar: 'bg-info',
    circle: 'bg-info-container text-on-info-container',
  },
};

/**
 * The conversation on a request: public replies everyone can see, and internal notes only support staff see.
 * It reads like a chat: your own messages sit on the right, everybody else's on the left, a person's messages in a row are
 * grouped, and a hold, a resolution or a rejection that came with words is a card of its own, so it is not mistaken for a reply.
 * New comments from the other side appear without a reload (a quiet refresh every 30 seconds).
 */
@Component({
  selector: 'app-conversation-panel',
  imports: [Avatar, Badge, CatchUpCard, DatePipe, Icon, ReactiveFormsModule, ReplyDraftBar],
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

      @if (canCatchUp()) {
        <app-catch-up
          [requestId]="request().id"
          [messageCount]="comments().length"
          [version]="request().rowVersion"
        />
      }

      <ol class="flex flex-col" data-testid="comment-list">
        @for (entry of thread(); track entry.key) {
          @if (entry.type === 'day') {
            <li role="separator" class="mt-gutter-md flex items-center gap-gutter-sm first:mt-0">
              <span class="h-px flex-1 bg-outline-variant"></span>
              <span
                class="rounded-full bg-surface-container px-gutter-md py-0.5 font-label text-label-md text-on-surface-variant"
                data-testid="comment-day-text"
                >{{ entry.label }}</span
              >
              <span class="h-px flex-1 bg-outline-variant"></span>
            </li>
          } @else if (entry.type === 'event') {
            @let look = eventLook(entry.comment);
            <li
              class="animate-enter relative mt-gutter-md overflow-hidden rounded-md border border-outline-variant bg-surface-container-lowest py-gutter-md pl-gutter-lg pr-gutter-md first:mt-0"
              [attr.data-kind]="entry.comment.kind"
              data-testid="comment-item"
            >
              <span class="absolute inset-y-0 left-0 w-1" [class]="look.bar" aria-hidden="true"></span>
              <div class="flex items-start gap-gutter-sm">
                <span
                  class="flex h-8 w-8 shrink-0 items-center justify-center rounded-full"
                  [class]="look.circle"
                  aria-hidden="true"
                >
                  <app-icon [name]="look.icon" [size]="18" />
                </span>
                <div class="flex min-w-0 flex-1 flex-col gap-gutter-xs">
                  <p class="font-body text-body-md text-on-surface" data-testid="comment-event-title-text">
                    <strong class="font-label text-label-lg" data-testid="comment-author-text">{{
                      entry.comment.authorName
                    }}</strong>
                    {{ look.verb }}
                  </p>
                  @if (entry.comment.kind === 'OnHold' && entry.comment.holdReason; as reason) {
                    <span
                      class="w-fit max-w-full rounded-sm border border-warning/20 bg-warning-container px-2.5 py-0.5 font-label text-label-md text-on-warning-container"
                      data-testid="comment-event-reason-chip"
                      >{{ holdLabel[reason] }}</span
                    >
                  }
                  @if (entry.comment.kind === 'Rejection') {
                    <span class="font-body text-body-sm text-on-surface-variant" data-testid="comment-event-note-text"
                      >This closes the request. It cannot be reopened.</span
                    >
                  }
                </div>
                <time
                  class="font-body text-body-sm tabular-nums text-on-surface-variant"
                  [attr.datetime]="entry.comment.createdAt"
                  data-testid="comment-time-text"
                  >{{ entry.comment.createdAt | date: 'HH:mm' }}</time
                >
              </div>
              <p
                class="mt-gutter-sm whitespace-pre-line break-words rounded-sm bg-surface-container-low px-gutter-md py-gutter-sm font-body text-body-md text-on-surface"
                data-testid="comment-body-text"
              >
                {{ entry.comment.body }}
              </p>
            </li>
          } @else {
            <li
              class="animate-enter flex items-start gap-gutter-sm first:mt-0"
              [class.flex-row-reverse]="entry.mine"
              [class.mt-gutter-md]="entry.first"
              [class.mt-1]="!entry.first"
              [attr.data-mine]="entry.mine"
              data-testid="comment-item"
            >
              @if (!entry.mine) {
                @if (entry.first) {
                  <app-avatar [name]="entry.comment.authorName" />
                } @else {
                  <span class="w-8 shrink-0" aria-hidden="true"></span>
                }
              }
              <div class="flex min-w-0 max-w-[85%] flex-col gap-gutter-xs" [class.items-end]="entry.mine">
                <div
                  class="flex flex-wrap items-center gap-gutter-sm"
                  [class.sr-only]="!entry.first"
                  [class.justify-end]="entry.mine"
                >
                  <span class="font-label text-label-lg text-on-surface" data-testid="comment-author-text">{{
                    entry.comment.authorName
                  }}</span>
                  <app-badge [tone]="entry.comment.isInternal ? 'warning' : roleTone(entry.comment)">
                    @if (entry.comment.isInternal) {
                      <app-icon name="lock" [size]="12" class="mr-1" />
                      <span data-testid="comment-internal-chip">Internal note</span>
                    } @else {
                      <span data-testid="comment-role-chip">{{ entry.comment.authorRole }}</span>
                    }
                  </app-badge>
                </div>
                <div
                  class="px-gutter-md py-gutter-sm rounded-lg"
                  [class]="bubbleClass(entry)"
                  data-testid="comment-bubble"
                >
                  <p class="whitespace-pre-line break-words font-body text-body-md" data-testid="comment-body-text">
                    {{ entry.comment.body }}
                  </p>
                  <time
                    class="mt-1 block text-right font-body text-body-sm tabular-nums"
                    [class]="entry.mine && !entry.comment.isInternal ? 'text-on-primary/75' : 'text-on-surface-variant'"
                    [attr.datetime]="entry.comment.createdAt"
                    data-testid="comment-time-text"
                    >{{ entry.comment.createdAt | date: 'HH:mm' }}</time
                  >
                </div>
              </div>
            </li>
          }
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

          @if (canDraft()) {
            <app-reply-draft-bar
              [requestId]="request().id"
              [blocked]="hasOwnText()"
              (drafted)="useDraft($event)"
            />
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
              (input)="onBodyInput()"
              (keydown.control.enter)="post()"
              (keydown.meta.enter)="post()"
              data-testid="comment-input"
            ></textarea>
          </label>

          @if (draft(); as current) {
            <p
              class="flex items-start gap-gutter-xs font-body text-body-sm text-on-surface-variant"
              data-testid="comment-draft-note-text"
            >
              <app-icon name="auto_awesome" [size]="16" class="mt-px shrink-0" />
              <span
                ><strong class="font-label text-label-md">{{ current.label }}.</strong> Read it and
                change what you need before you post it.</span
              >
            </p>
          }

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
            <div class="flex items-center gap-gutter-sm">
              <span class="hidden font-body text-body-sm text-on-surface-variant sm:inline"
                >Ctrl + Enter to send</span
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
  private readonly ai = inject(AiService);
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  private readonly auth = inject(AuthService);

  readonly request = input.required<RequestDetail>();
  /** Change this to make the panel fetch again, for example after a status change added a comment. */
  readonly refreshKey = input(0);
  /** A message the requester can see was posted. An internal note is not reported. */
  readonly replied = output<void>();

  protected readonly comments = signal<RequestComment[]>([]);
  protected readonly loading = signal(true);
  protected readonly loadError = signal<string | null>(null);
  protected readonly posting = signal(false);
  protected readonly postError = signal<string | null>(null);

  /** True while the composer writes an internal note instead of a public reply. */
  protected readonly internal = signal(false);
  protected readonly canComment = computed(() => this.request().actions.includes('Comment'));
  protected readonly canNote = computed(() => this.request().actions.includes('AddInternalNote'));

  /** Whether the staff help is switched on. Until the page knows, it is not offered. */
  protected readonly workbenchOn = signal(false);
  /** The AI draft that is in the reply box now, until the box is emptied or the reply is posted. */
  protected readonly draft = signal<ReplyDraft | null>(null);
  private readonly bodyText = signal('');

  protected readonly holdLabel = HOLD_REASON_LABEL;

  /** What the screen shows: the replies in runs, a divider for each day, and a card for each status change with words. */
  protected readonly thread = computed(() =>
    buildThread(this.comments(), this.auth.user()?.id ?? null),
  );

  protected readonly canCatchUp = computed(
    () => this.workbenchOn() && this.canNote() && this.comments().length >= CATCH_UP_FROM,
  );
  protected readonly canDraft = computed(
    () => this.workbenchOn() && this.canNote() && !this.internal(),
  );
  /** Words the person wrote themselves. A draft would replace them, so it is not offered then. */
  protected readonly hasOwnText = computed(
    () => this.bodyText().trim() !== '' && this.draft() === null,
  );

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
    this.ai
      .features()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (features) => this.workbenchOn.set(features.workbench),
        error: () => undefined,
      });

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

  protected eventLook(comment: RequestComment) {
    return EVENT_LOOK[comment.kind as EventKind];
  }

  /** The colour and corners of a bubble: yours in the main colour on the right, others' on the left, notes in yellow. */
  protected bubbleClass(entry: MessageEntry): string {
    const colour = entry.comment.isInternal
      ? 'border border-warning/30 bg-warning-container text-on-surface'
      : entry.mine
        ? 'bg-primary text-on-primary'
        : 'bg-surface-container-low text-on-surface';
    const side = entry.mine ? 'rounded-br-sm' : 'rounded-bl-sm';
    const top = entry.first ? '' : entry.mine ? 'rounded-tr-sm' : 'rounded-tl-sm';
    return `${colour} ${side} ${top}`;
  }

  protected roleTone(comment: RequestComment): 'info' | 'primary' | 'neutral' {
    return comment.authorRole === 'Requester'
      ? 'neutral'
      : comment.authorRole === 'Assignee'
        ? 'info'
        : 'primary';
  }

  /** Puts a draft in the reply box. Nothing is posted: the person reads it, changes it and posts it. */
  protected useDraft(draft: ReplyDraft): void {
    this.form.controls.body.setValue(draft.text.slice(0, 2000));
    this.form.controls.body.markAsDirty();
    this.bodyText.set(this.form.controls.body.value);
    this.draft.set(draft);
  }

  /** Emptying the box drops the draft: what is written next is the person's own. */
  protected onBodyInput(): void {
    this.bodyText.set(this.form.controls.body.value);
    if (this.form.controls.body.value.trim() === '') {
      this.draft.set(null);
    }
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
    const isInternal = this.canNote() && this.internal();
    // Only a public reply counts a draft as used. A draft moved to an internal note was not used as a reply.
    const draftId = !isInternal ? (this.draft()?.interactionId ?? null) : null;
    this.requestsService
      .addComment(this.request().id, body, isInternal, draftId)
      .pipe(finalize(() => this.posting.set(false)))
      .subscribe({
        next: (comment) => {
          this.comments.update((list) =>
            list.some((item) => item.id === comment.id) ? list : [...list, comment],
          );
          this.form.controls.body.reset('');
          this.bodyText.set('');
          this.draft.set(null);
          if (!isInternal) {
            this.replied.emit();
          }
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
