import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  afterRenderEffect,
  computed,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject, finalize, takeUntil } from 'rxjs';
import { AiService } from '../../core/api/ai.service';
import { IntakeAnswer, IntakeDraft, IntakeMessage } from '../../core/api/ai.models';
import { toApiProblem } from '../../core/api/api-problem';
import { SubCategory } from '../../core/api/requests.models';
import { Icon } from '../../shared/ui/icon';
import { IntakeDraftCard } from './intake-draft-card';

/** The server accepts a chat of at most 20 messages of at most 1,000 characters each. */
export const INTAKE_MAX_MESSAGES = 20;
export const INTAKE_MAX_LENGTH = 1000;

export const INTAKE_GREETING =
  'Hi! Tell me what is going wrong, or what you need, in your own words. I will ask a few questions and put together a request for you to review.';

export const INTAKE_QUICK_STARTS = [
  'My laptop is not working',
  'I need VPN access',
  'I forgot my password',
];

interface ChatLine {
  role: IntakeMessage['role'];
  text: string;
}

type Failure = 'busy' | 'failed';

/** What the chat hands to the form when the Requester asks to review the draft. */
export interface IntakeHandover {
  draft: IntakeDraft;
  interactionId: number | null;
}

/**
 * A chat that interviews the Requester and drafts the request. It never creates anything: the draft goes to the normal form and
 * the Requester submits from there. The whole chat is sent on every turn, so the server keeps nothing between turns.
 */
@Component({
  selector: 'app-intake-chat',
  imports: [Icon, IntakeDraftCard],
  templateUrl: './intake-chat.html',
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class IntakeChat {
  private readonly ai = inject(AiService);
  private readonly destroyRef = inject(DestroyRef);

  /** The catalog the page already loaded, for the rules that come with the chosen sub-category. */
  readonly subCategories = input.required<SubCategory[]>();

  /** The Requester wants the draft in the form. */
  readonly useDraft = output<IntakeHandover>();
  /** The Requester prefers the form to the chat. */
  readonly useForm = output<void>();
  /** The server says the assistant is switched off. The page stops offering it. */
  readonly unavailable = output<void>();

  protected readonly greeting = INTAKE_GREETING;
  protected readonly quickStarts = INTAKE_QUICK_STARTS;
  protected readonly maxLength = INTAKE_MAX_LENGTH;

  protected readonly lines = signal<ChatLine[]>([]);
  protected readonly text = signal('');
  protected readonly thinking = signal(false);
  protected readonly failure = signal<Failure | null>(null);
  protected readonly answer = signal<IntakeAnswer | null>(null);

  protected readonly canSend = computed(() => this.lines().length < INTAKE_MAX_MESSAGES);
  protected readonly canSubmit = computed(
    () => this.text().trim().length > 0 && !this.thinking() && this.canSend(),
  );
  protected readonly chosenSubCategory = computed(() => {
    const id = this.answer()?.draft.subCategoryId;
    return id ? (this.subCategories().find((item) => item.id === id) ?? null) : null;
  });

  private interactionId: number | null = null;
  private readonly reset$ = new Subject<void>();
  private readonly log = viewChild<ElementRef<HTMLElement>>('log');
  private readonly composer = viewChild<ElementRef<HTMLTextAreaElement>>('composer');

  constructor() {
    // Keep the newest message in view.
    afterRenderEffect(() => {
      this.lines();
      this.thinking();
      this.failure();
      const element = this.log()?.nativeElement;
      if (element) {
        element.scrollTop = element.scrollHeight;
      }
    });
  }

  protected onInput(event: Event): void {
    this.text.set((event.target as HTMLTextAreaElement).value);
  }

  /** Enter sends and Shift+Enter starts a new line. Enter while an input method is composing a character is left alone. */
  protected onEnter(event: Event): void {
    const key = event as KeyboardEvent;
    if (key.shiftKey || key.isComposing) {
      return;
    }
    key.preventDefault();
    this.send();
  }

  protected quickStart(text: string): void {
    this.text.set(text);
    this.send();
  }

  protected send(): void {
    if (!this.canSubmit()) {
      return;
    }

    const text = this.text().trim();
    this.lines.update((lines) => [...lines, { role: 'user', text }]);
    this.text.set('');
    this.composer()?.nativeElement.focus();
    this.ask();
  }

  /** Asks again with the same chat, after a failure. */
  protected retry(): void {
    if (!this.thinking()) {
      this.ask();
    }
  }

  protected startOver(): void {
    this.reset$.next();
    this.lines.set([]);
    this.answer.set(null);
    this.failure.set(null);
    this.thinking.set(false);
    this.text.set('');
    this.interactionId = null;
    this.composer()?.nativeElement.focus();
  }

  protected handOver(): void {
    const answer = this.answer();
    if (answer?.draft.subCategoryId) {
      this.useDraft.emit({ draft: answer.draft, interactionId: answer.interactionId });
    }
  }

  private ask(): void {
    this.failure.set(null);
    this.thinking.set(true);
    const transcript: IntakeMessage[] = this.lines().map(({ role, text }) => ({ role, text }));

    this.ai
      .intake(transcript, this.interactionId)
      .pipe(
        takeUntil(this.reset$),
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.thinking.set(false)),
      )
      .subscribe({
        next: (answer) => {
          this.interactionId = answer.interactionId;
          this.answer.set(answer);
          this.lines.update((lines) => [...lines, { role: 'assistant', text: answer.reply }]);
        },
        error: (error: unknown) => {
          const status = toApiProblem(error).status;
          if (status === 404) {
            this.unavailable.emit();
            return;
          }
          this.failure.set(status === 429 ? 'busy' : 'failed');
        },
      });
  }
}
