import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  afterRenderEffect,
  computed,
  effect,
  inject,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink } from '@angular/router';
import { filter, map } from 'rxjs';
import { AttentionSeverity } from '../../core/api/ai.models';
import { SlaState } from '../../core/api/requests.models';
import { AuthService } from '../../core/auth/auth.service';
import { PriorityBadge } from '../../shared/badges/priority-badge';
import { Icon } from '../../shared/ui/icon';
import { ASSISTANT_MAX_LENGTH, AssistantStore } from './assistant-store';

export const ASSISTANT_GREETING =
  'Hi! I know your open requests and the ones you resolved lately. Ask me what to do first, who has answered, what is on hold, whether new requests come to you, or how something works.';

export const REQUESTER_GREETING =
  'Hi! I know your open requests, the ones resolved lately and any approvals waiting for your decision. Ask me what is happening, whether you need to do anything, how long something takes, or how things work here.';

export const REQUESTER_QUICK_STARTS = [
  'What is the status of my open requests?',
  'Do I need to do anything?',
  'Has support replied to me?',
  'Is anything waiting for my decision?',
  'How long does each kind of request take?',
  'Can I reopen a resolved request?',
];

export const ADMIN_GREETING =
  'Hi! I can look into anything on the Admin side: requests, people, workload, who asks to hand a request over, routing, approvals, reports and the audit log, and explain how things work. I only read and point you to the right screen. I never change anything.';

export const ADMIN_QUICK_STARTS = [
  'What needs my attention first?',
  'Who has the most overdue requests?',
  'Which requests are on hold although the Requester has answered?',
  'Does anyone ask to hand over a request?',
  'Is any sub-category without an available Assignee?',
  'How are ratings this month?',
];

export const ASSISTANT_QUICK_STARTS = [
  'What needs my first attention?',
  'Has a requester answered on a request I put on hold?',
  'Any new messages since I last replied?',
  'What is overdue or at risk?',
  'Which requests are waiting for approval?',
  'Does a requester say it is fixed on a request that is still open?',
];

/** What differs between the two assistants on screen: the words. The chat itself works the same for both. */
export interface AssistantCopy {
  title: string;
  scope: string;
  greeting: string;
  quickStarts: string[];
  reading: string;
  placeholder: string;
}

const ASSIGNEE_COPY: AssistantCopy = {
  title: 'Queue assistant',
  scope: 'Reads only your own requests. It cannot change anything.',
  greeting: ASSISTANT_GREETING,
  quickStarts: ASSISTANT_QUICK_STARTS,
  reading: 'Reading your queue...',
  placeholder: 'Ask about your requests',
};

const REQUESTER_COPY: AssistantCopy = {
  title: 'Request assistant',
  scope: 'Reads only your own requests and approvals. It cannot change anything.',
  greeting: REQUESTER_GREETING,
  quickStarts: REQUESTER_QUICK_STARTS,
  reading: 'Reading your requests...',
  placeholder: 'Ask about your requests',
};

const ADMIN_COPY: AssistantCopy = {
  title: 'Admin assistant',
  scope: 'Reads everything on the Admin side. It cannot change anything.',
  greeting: ADMIN_GREETING,
  quickStarts: ADMIN_QUICK_STARTS,
  reading: 'Looking into it...',
  placeholder: 'Ask about requests, people, routing, or how things work',
};

/**
 * The assistant of an Assignee (their queue), a Requester (their requests and approvals) or an Admin (the whole help desk): a button at
 * the bottom of every page that opens a chat. It only reads. The chat lives in the browser for the session (see the store), and every
 * request an answer names is a card that opens that request. An Admin's answers also carry the screens worth opening, and an empty
 * chat shows what needs the Admin's attention.
 */
@Component({
  selector: 'app-assistant-widget',
  imports: [Icon, NgTemplateOutlet, PriorityBadge, RouterLink],
  templateUrl: './assistant-widget.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AssistantWidget {
  protected readonly store = inject(AssistantStore);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  private readonly url = toSignal(
    this.router.events.pipe(
      filter((event): event is NavigationEnd => event instanceof NavigationEnd),
      map((event) => event.urlAfterRedirects),
    ),
    { initialValue: this.router.url },
  );

  protected readonly isAdmin = computed(() => this.auth.user()?.role === 'Admin');
  protected readonly copy = computed(() => {
    const role = this.auth.user()?.role;
    return role === 'Admin' ? ADMIN_COPY : role === 'Requester' ? REQUESTER_COPY : ASSIGNEE_COPY;
  });
  protected readonly maxLength = ASSISTANT_MAX_LENGTH;
  protected readonly text = signal('');

  /**
   * Everyone who signs in has an assistant, and only when the server says it is on. On the New request page the Requester already has
   * a chat of their own, so the button steps aside there.
   */
  protected readonly visible = computed(() => {
    const role = this.auth.user()?.role;
    const onNewRequest = this.url().split(/[?#]/)[0].startsWith('/requests/new');
    return (
      (role === 'Assignee' || role === 'Admin' || (role === 'Requester' && !onNewRequest)) &&
      this.store.enabled() === true
    );
  });
  private readonly emptyChat = computed(() => this.store.lines().length === 0);
  protected readonly canSend = computed(
    () => this.text().trim().length > 0 && !this.store.thinking(),
  );

  private readonly log = viewChild<ElementRef<HTMLElement>>('log');
  private readonly composer = viewChild<ElementRef<HTMLTextAreaElement>>('composer');

  constructor() {
    effect(() => {
      const role = this.auth.user()?.role;
      if (role === 'Assignee' || role === 'Requester' || role === 'Admin') {
        untracked(() => this.store.checkAvailable());
      }
    });

    // An Admin who opens an empty chat sees what needs attention now, so it is asked each time the chat is empty and open.
    effect(() => {
      if (this.isAdmin() && this.visible() && this.store.open() && this.emptyChat()) {
        untracked(() => this.store.loadAttention());
      }
    });

    // Keep the newest message in view, and put the cursor in the box when the panel opens. An empty chat stays at the top, where the
    // greeting is.
    afterRenderEffect(() => {
      const lines = this.store.lines();
      this.store.thinking();
      this.store.failure();
      const element = this.log()?.nativeElement;
      if (element) {
        element.scrollTop = lines.length === 0 ? 0 : element.scrollHeight;
      }
    });

    let wasOpen = false;
    afterRenderEffect(() => {
      const open = this.store.open() && this.visible();
      if (open && !wasOpen) {
        this.composer()?.nativeElement.focus();
      }
      wasOpen = open;
    });
  }

  protected toggle(): void {
    this.store.toggle();
  }

  protected close(): void {
    this.store.close();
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

  protected send(): void {
    if (!this.canSend()) {
      return;
    }

    this.store.ask(this.text());
    this.text.set('');
    this.composer()?.nativeElement.focus();
  }

  protected severityWord(severity: AttentionSeverity): string {
    return severity === 'high'
      ? 'Urgent'
      : severity === 'medium'
        ? 'Watch'
        : 'For your information';
  }

  protected severityClass(severity: AttentionSeverity): string {
    return severity === 'high'
      ? 'text-error'
      : severity === 'medium'
        ? 'text-warning'
        : 'text-on-surface-variant';
  }

  /** On a narrow screen the chat covers the page, so following a link closes it. Beside the page it stays open. */
  protected onLink(): void {
    if (
      typeof window.matchMedia === 'function' &&
      !window.matchMedia('(min-width: 640px)').matches
    ) {
      this.close();
    }
  }

  /** The words for the time left carry the meaning; the colour only backs them up. */
  protected dueClass(state: SlaState): string {
    return state === 'Overdue' ? 'font-bold text-error' : state === 'AtRisk' ? 'text-error' : '';
  }
}
