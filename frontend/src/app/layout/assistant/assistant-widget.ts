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
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink } from '@angular/router';
import { filter, map } from 'rxjs';
import { SlaState } from '../../core/api/requests.models';
import { AuthService } from '../../core/auth/auth.service';
import { PriorityBadge } from '../../shared/badges/priority-badge';
import { Icon } from '../../shared/ui/icon';
import { ASSISTANT_MAX_LENGTH, AssistantStore } from './assistant-store';

export const ASSISTANT_GREETING =
  'Hi! I know your open requests and the ones you resolved lately. Ask me what to do first, what is waiting, what is new, or how something works.';

export const REQUESTER_GREETING =
  'Hi! I know your open requests, the ones resolved lately and any approvals waiting for your decision. Ask me what is happening, whether you need to do anything, or how long something takes.';

export const REQUESTER_QUICK_STARTS = [
  'What is the status of my open requests?',
  'Do I need to do anything?',
  'Has support replied to me?',
  'Which of my requests are waiting for an approval?',
  'Is anything waiting for my decision?',
  'How long does each kind of request take?',
];

export const ASSISTANT_QUICK_STARTS = [
  'What needs my first attention?',
  'Which requests are waiting for approval?',
  'Any new messages since I last replied?',
  'What is overdue or at risk?',
  'Which requests were assigned to me today?',
  'Does a requester say it is fixed on a request that is still open?',
];

/** What differs between the two assistants on screen: the words. The chat itself works the same for both. */
export interface AssistantCopy {
  title: string;
  scope: string;
  greeting: string;
  quickStarts: string[];
  reading: string;
}

const ASSIGNEE_COPY: AssistantCopy = {
  title: 'Queue assistant',
  scope: 'Reads only your own requests. It cannot change anything.',
  greeting: ASSISTANT_GREETING,
  quickStarts: ASSISTANT_QUICK_STARTS,
  reading: 'Reading your queue...',
};

const REQUESTER_COPY: AssistantCopy = {
  title: 'Request assistant',
  scope: 'Reads only your own requests and approvals. It cannot change anything.',
  greeting: REQUESTER_GREETING,
  quickStarts: REQUESTER_QUICK_STARTS,
  reading: 'Reading your requests...',
};

/**
 * The assistant of an Assignee (their queue) or a Requester (their requests and approvals): a button at the bottom of every page that
 * opens a chat. It only reads. The chat lives
 * in the browser for the session (see the store), and every request an answer names is a card that opens that request.
 */
@Component({
  selector: 'app-assistant-widget',
  imports: [Icon, PriorityBadge, RouterLink],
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

  protected readonly copy = computed(() =>
    this.auth.user()?.role === 'Requester' ? REQUESTER_COPY : ASSIGNEE_COPY,
  );
  protected readonly maxLength = ASSISTANT_MAX_LENGTH;
  protected readonly text = signal('');

  /**
   * An Assignee or a Requester has an assistant, and only when the server says it is on. On the New request page the Requester already has
   * a chat of their own, so the button steps aside there.
   */
  protected readonly visible = computed(() => {
    const role = this.auth.user()?.role;
    const onNewRequest = this.url().split(/[?#]/)[0].startsWith('/requests/new');
    return (
      (role === 'Assignee' || (role === 'Requester' && !onNewRequest)) &&
      this.store.enabled() === true
    );
  });
  protected readonly canSend = computed(
    () => this.text().trim().length > 0 && !this.store.thinking(),
  );

  private readonly log = viewChild<ElementRef<HTMLElement>>('log');
  private readonly composer = viewChild<ElementRef<HTMLTextAreaElement>>('composer');

  constructor() {
    effect(() => {
      const role = this.auth.user()?.role;
      if (role === 'Assignee' || role === 'Requester') {
        untracked(() => this.store.checkAvailable());
      }
    });

    // Keep the newest message in view, and put the cursor in the box when the panel opens.
    afterRenderEffect(() => {
      this.store.lines();
      this.store.thinking();
      this.store.failure();
      const element = this.log()?.nativeElement;
      if (element) {
        element.scrollTop = element.scrollHeight;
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

  /** The words for the time left carry the meaning; the colour only backs them up. */
  protected dueClass(state: SlaState): string {
    return state === 'Overdue' ? 'font-bold text-error' : state === 'AtRisk' ? 'text-error' : '';
  }
}
