import { Injectable, effect, inject, signal, untracked } from '@angular/core';
import { Subscription, finalize } from 'rxjs';
import {
  AdminAttentionItem,
  AdminLink,
  AssistantAnswer,
  AssistantMessage,
  AssistantRequestCard,
} from '../../core/api/ai.models';
import { AiService } from '../../core/api/ai.service';
import { toApiProblem } from '../../core/api/api-problem';
import { AuthService } from '../../core/auth/auth.service';

/** What the server takes: a question of at most 1,000 characters, in a chat of at most 20 messages. */
export const ASSISTANT_MAX_LENGTH = 1000;
/** How much of the chat goes with each question. The server keeps nothing between questions. */
export const ASSISTANT_CONTEXT_MESSAGES = 10;
/** How many lines are kept in the browser for the session. */
export const ASSISTANT_KEPT_LINES = 40;

export const ASSISTANT_STORAGE_PREFIX = 'helpdesk.assistant.';

/** One line of the chat as it is shown. An answer also carries the requests it is about and where its wording came from. */
export interface AssistantLine {
  fromUser: boolean;
  text: string;
  requests?: AssistantRequestCard[];
  label?: string;
  onTopic?: boolean;
  /** The answer ends with a button to the New request page. */
  suggestNewRequest?: boolean;
  /** Only an Admin's answer: the screens worth opening. */
  links?: AdminLink[];
  /** Only an Admin's answer: what was looked at to write it. */
  checked?: string[];
}

export type AssistantFailure = 'busy' | 'failed';

interface Saved {
  lines: AssistantLine[];
  open: boolean;
}

/**
 * The state of the assistant chat for the signed-in Assignee, Requester or Admin. It lives in the browser tab only, in session storage under the
 * person's id: it survives moving between pages and a reload, and it is gone when the person signs out or the tab closes. The server
 * keeps nothing. Signing in as someone else starts an empty chat, so a chat never shows to the wrong person.
 */
@Injectable({ providedIn: 'root' })
export class AssistantStore {
  private readonly ai = inject(AiService);
  private readonly auth = inject(AuthService);

  readonly lines = signal<AssistantLine[]>([]);
  readonly open = signal(false);
  readonly thinking = signal(false);
  readonly failure = signal<AssistantFailure | null>(null);
  /** Whether the server offers the assistant: null until it has said. */
  readonly enabled = signal<boolean | null>(null);
  /** For an Admin: what needs attention now, found by the help desk's rules. Null until it has been loaded. */
  readonly attention = signal<AdminAttentionItem[] | null>(null);
  readonly attentionFailed = signal(false);

  private owner: number | null = null;
  private request: Subscription | null = null;
  private attentionRequest: Subscription | null = null;

  constructor() {
    effect(() => {
      const id = this.auth.user()?.id ?? null;
      untracked(() => this.switchTo(id));
    });

    effect(() => {
      const lines = this.lines();
      const open = this.open();
      untracked(() => this.save(lines, open));
    });
  }

  /** Asks the server once whether the assistant is on. A failure hides it: better no button than one that cannot work. */
  checkAvailable(): void {
    if (this.enabled() !== null) {
      return;
    }

    this.ai.features().subscribe({
      next: (features) => {
        const role = this.auth.user()?.role;
        this.enabled.set(
          role === 'Admin'
            ? features.adminAssistant
            : role === 'Requester'
              ? features.requesterAssistant
              : features.assistant,
        );
      },
      error: () => this.enabled.set(false),
    });
  }

  /**
   * For an Admin, asks the server what needs attention now. It is the help desk's own rules, so it is quick and it is asked again each time
   * the panel is opened on an empty chat, because the answer changes. A failure leaves the chat usable and says so.
   */
  loadAttention(): void {
    if (this.auth.user()?.role !== 'Admin' || this.enabled() !== true) {
      return;
    }

    const owner = this.owner;
    this.attentionRequest?.unsubscribe();
    this.attentionFailed.set(false);
    this.attentionRequest = this.ai.adminAttention(this.utcOffset()).subscribe({
      next: (items) => {
        if (owner === this.owner) {
          this.attention.set(items);
        }
      },
      error: () => {
        if (owner === this.owner) {
          this.attention.set(null);
          this.attentionFailed.set(true);
        }
      },
    });
  }

  toggle(): void {
    this.open.update((open) => !open);
  }

  close(): void {
    this.open.set(false);
  }

  ask(text: string): void {
    const question = text.trim().slice(0, ASSISTANT_MAX_LENGTH);
    if (question.length === 0 || this.thinking()) {
      return;
    }

    this.lines.update((lines) => this.keep([...lines, { fromUser: true, text: question }]));
    this.send();
  }

  /** Asks again with the same chat, after a failure. */
  retry(): void {
    const last = this.lines().at(-1);
    if (!this.thinking() && last?.fromUser) {
      this.send();
    }
  }

  reset(): void {
    this.cancel();
    this.lines.set([]);
    this.failure.set(null);
  }

  private send(): void {
    this.failure.set(null);
    this.thinking.set(true);
    const transcript: AssistantMessage[] = this.lines()
      .slice(-ASSISTANT_CONTEXT_MESSAGES)
      .map(({ fromUser, text }) => ({ fromUser, text }));

    const offset = this.utcOffset();
    const owner = this.owner;
    const role = this.auth.user()?.role;

    this.request?.unsubscribe();
    const call =
      role === 'Admin'
        ? this.ai.adminAssistant(transcript, offset)
        : role === 'Requester'
          ? this.ai.requesterAssistant(transcript, offset)
          : this.ai.assistant(transcript, offset);
    this.request = call.pipe(finalize(() => this.thinking.set(false))).subscribe({
      next: (answer) => {
        if (owner === this.owner) {
          this.lines.update((lines) => this.keep([...lines, this.toLine(answer)]));
        }
      },
      error: (error: unknown) => {
        if (owner !== this.owner) {
          return;
        }

        const status = toApiProblem(error).status;
        if (status === 404) {
          this.enabled.set(false);
          return;
        }

        this.failure.set(status === 429 ? 'busy' : 'failed');
      },
    });
  }

  /** The browser reports the minutes it is behind UTC, so the offset ahead of UTC is the other way round. */
  private utcOffset(): number {
    return -new Date().getTimezoneOffset();
  }

  private toLine(answer: AssistantAnswer): AssistantLine {
    return {
      fromUser: false,
      text: answer.text,
      requests: answer.requests,
      label: answer.label,
      onTopic: answer.onTopic,
      suggestNewRequest: answer.suggestNewRequest === true,
      links: answer.links ?? [],
      checked: answer.checked ?? [],
    };
  }

  private keep(lines: AssistantLine[]): AssistantLine[] {
    return lines.length > ASSISTANT_KEPT_LINES ? lines.slice(-ASSISTANT_KEPT_LINES) : lines;
  }

  private cancel(): void {
    this.request?.unsubscribe();
    this.request = null;
    this.attentionRequest?.unsubscribe();
    this.attentionRequest = null;
    this.thinking.set(false);
  }

  /** Another person (or nobody) is signed in now: drop what the last one saw and load this person's own chat. */
  private switchTo(id: number | null): void {
    if (id === this.owner) {
      return;
    }

    this.cancel();

    // The person who had the chat has signed out, so what they asked is not kept for the next one.
    if (this.owner !== null) {
      try {
        sessionStorage.removeItem(ASSISTANT_STORAGE_PREFIX + this.owner);
      } catch {
        // Nothing to clear when storage is not available.
      }
    }

    this.owner = id;
    this.failure.set(null);
    this.enabled.set(null);
    this.attention.set(null);
    this.attentionFailed.set(false);

    const saved = id === null ? null : this.restore(id);
    this.lines.set(saved?.lines ?? []);
    this.open.set(saved?.open ?? false);
  }

  private restore(id: number): Saved | null {
    try {
      const raw = sessionStorage.getItem(ASSISTANT_STORAGE_PREFIX + id);
      if (!raw) {
        return null;
      }

      const saved = JSON.parse(raw) as Saved;
      return Array.isArray(saved.lines)
        ? { lines: saved.lines.slice(-ASSISTANT_KEPT_LINES), open: saved.open === true }
        : null;
    } catch {
      return null;
    }
  }

  private save(lines: AssistantLine[], open: boolean): void {
    if (this.owner === null) {
      return;
    }

    try {
      if (lines.length === 0 && !open) {
        sessionStorage.removeItem(ASSISTANT_STORAGE_PREFIX + this.owner);
      } else {
        sessionStorage.setItem(
          ASSISTANT_STORAGE_PREFIX + this.owner,
          JSON.stringify({ lines, open } satisfies Saved),
        );
      }
    } catch {
      // Storage can be full or switched off. The chat still works for this page view.
    }
  }
}
