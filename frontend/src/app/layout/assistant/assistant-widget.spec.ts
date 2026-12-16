import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { Observable, of, throwError } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  AdminAttentionItem,
  AiFeatures,
  AssistantAnswer,
  AssistantMessage,
} from '../../core/api/ai.models';
import { AiService } from '../../core/api/ai.service';
import { AuthUser } from '../../core/auth/auth.models';
import { AuthService } from '../../core/auth/auth.service';
import {
  ADMIN_GREETING,
  ADMIN_QUICK_STARTS,
  ASSISTANT_GREETING,
  ASSISTANT_QUICK_STARTS,
  AssistantWidget,
  REQUESTER_GREETING,
  REQUESTER_QUICK_STARTS,
} from './assistant-widget';

const sam: AuthUser = {
  id: 7,
  email: 'sam@helpdesk.local',
  fullName: 'Sam Assignee',
  role: 'Assignee',
};
const ravi: AuthUser = {
  id: 3,
  email: 'ravi@helpdesk.local',
  fullName: 'Ravi Requester',
  role: 'Requester',
};
const asha: AuthUser = {
  id: 1,
  email: 'asha@helpdesk.local',
  fullName: 'Asha Admin',
  role: 'Admin',
};

const answer = (over: Partial<AssistantAnswer> = {}): AssistantAnswer => ({
  text: 'Start with these:\n- IT-000101 Mail is down: Overdue by 2h',
  requests: [
    {
      id: 5,
      reference: 'IT-000101',
      title: 'Mail is down',
      status: 'In Progress',
      priority: 'High',
      sla: 'Overdue',
      dueText: 'overdue by 2h',
    },
    {
      id: 6,
      reference: 'IT-000102',
      title: 'VPN is slow',
      status: 'New',
      priority: 'Medium',
      sla: 'OnTrack',
      dueText: 'on track, 1d left',
    },
  ],
  source: 'basic',
  label: 'Basic answer',
  onTopic: true,
  ...over,
});

const features = (
  assistant: boolean,
  requesterAssistant = assistant,
  adminAssistant = assistant,
): AiFeatures => ({
  intake: true,
  assigneeSuggestion: true,
  workbench: true,
  digest: true,
  assistant,
  requesterAssistant,
  adminAssistant,
});
const httpError = (status: number) =>
  new HttpErrorResponse({ status, error: { status, title: 'x', detail: 'x' } });

async function render(
  options: {
    user?: AuthUser | null;
    assistantOn?: boolean;
    requesterOn?: boolean;
    adminOn?: boolean;
    attention?: () => Observable<AdminAttentionItem[]>;
    reply?: (messages: AssistantMessage[], offset: number) => Observable<AssistantAnswer>;
  } = {},
) {
  const ask = vi.fn(options.reply ?? (() => of(answer())));
  const requesterAsk = vi.fn(options.reply ?? (() => of(answer())));
  const adminAsk = vi.fn(options.reply ?? (() => of(answer())));
  const readAttention = vi.fn(options.attention ?? (() => of([])));
  const check = vi.fn(() =>
    of(
      features(
        options.assistantOn ?? true,
        options.requesterOn ?? options.assistantOn ?? true,
        options.adminOn ?? options.assistantOn ?? true,
      ),
    ),
  );
  await TestBed.configureTestingModule({
    imports: [AssistantWidget],
    providers: [
      provideRouter([{ path: '**', children: [] }]),
      {
        provide: AiService,
        useValue: {
          assistant: ask,
          requesterAssistant: requesterAsk,
          adminAssistant: adminAsk,
          adminAttention: readAttention,
          features: check,
        },
      },
      {
        provide: AuthService,
        useValue: {
          user: signal<AuthUser | null>(options.user === undefined ? sam : options.user),
        },
      },
    ],
  }).compileComponents();

  const fixture = TestBed.createComponent(AssistantWidget);
  const element = fixture.nativeElement as HTMLElement;
  const byId = (id: string) => element.querySelector<HTMLElement>(`[data-testid="${id}"]`);
  const all = (id: string) =>
    Array.from(element.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`));
  const settle = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  await settle();

  const open = async () => {
    byId('assistant-launch-btn')!.click();
    await settle();
  };
  const write = async (text: string) => {
    const input = byId('assistant-composer-input') as HTMLTextAreaElement;
    input.value = text;
    input.dispatchEvent(new Event('input'));
    await settle();
  };
  const send = async () => {
    (byId('assistant-send-btn') as HTMLButtonElement).click();
    await settle();
  };
  const messages = () =>
    all('assistant-message').map(
      (line) =>
        `${line.dataset['role']}: ${line.querySelector('[data-testid="assistant-message-text"]')?.textContent?.trim()}`,
    );

  const go = async (url: string) => {
    await TestBed.inject(Router).navigateByUrl(url);
    await settle();
  };

  return {
    fixture,
    element,
    byId,
    all,
    settle,
    open,
    write,
    send,
    messages,
    ask,
    requesterAsk,
    adminAsk,
    readAttention,
    check,
    go,
  };
}

describe('AssistantWidget', () => {
  beforeEach(() => sessionStorage.clear());
  afterEach(() => sessionStorage.clear());

  it('offers a button to an Assignee when the server has the assistant on, and asks the server only once', async () => {
    const { byId, check } = await render();

    expect(byId('assistant-launch-btn')?.textContent).toContain('Ask the assistant');
    expect(byId('assistant-launch-btn')?.getAttribute('aria-expanded')).toBe('false');
    expect(byId('assistant-panel')).toBeNull();
    expect(check).toHaveBeenCalledTimes(1);
  });

  it('offers an Admin the button when the server has the Admin assistant on', async () => {
    const { byId, check } = await render({ user: asha });

    expect(byId('assistant-launch-btn')).not.toBeNull();
    expect(check).toHaveBeenCalledTimes(1);
  });

  it('shows nothing to an Admin when only the other assistants are on', async () => {
    const { byId } = await render({ user: asha, adminOn: false });

    expect(byId('assistant-launch-btn')).toBeNull();
  });

  it('shows nothing when the server has the assistant off', async () => {
    const { byId } = await render({ assistantOn: false });

    expect(byId('assistant-launch-btn')).toBeNull();
  });

  it('opens a panel with a greeting, what it can and cannot do, and questions to start with', async () => {
    const { byId, all, open } = await render();

    await open();

    expect(byId('assistant-panel')?.getAttribute('role')).toBe('dialog');
    expect(byId('assistant-launch-btn')?.getAttribute('aria-expanded')).toBe('true');
    expect(byId('assistant-greeting')?.textContent).toContain(ASSISTANT_GREETING);
    expect(byId('assistant-scope-text')?.textContent).toContain('only your own requests');
    expect(byId('assistant-scope-text')?.textContent).toContain('cannot change anything');
    expect(byId('assistant-privacy-text')?.textContent).toContain(
      'hidden before your question reaches an AI model',
    );
    expect(all('assistant-quick-btn').map((button) => button.textContent?.trim())).toEqual(
      ASSISTANT_QUICK_STARTS,
    );
    expect((byId('assistant-send-btn') as HTMLButtonElement).disabled).toBe(true);
    expect(byId('assistant-reset-btn')).toBeNull();
  });

  it('answers a quick start with the text and one card per request, each opening the request', async () => {
    const { all, byId, open, settle, messages, ask } = await render();
    await open();

    all('assistant-quick-btn')[0].click();
    await settle();

    expect(ask).toHaveBeenCalledTimes(1);
    expect(messages()).toEqual([
      'user: What needs my first attention?',
      'assistant: Start with these:\n- IT-000101 Mail is down: Overdue by 2h',
    ]);
    const cards = all('assistant-card');
    expect(cards.map((card) => card.getAttribute('href'))).toEqual(['/requests/5', '/requests/6']);
    expect(cards[0].textContent).toContain('IT-000101');
    expect(cards[0].textContent).toContain('Mail is down');
    expect(cards[0].textContent).toContain('High');
    expect(cards[0].textContent).toContain('In Progress');
    expect(
      cards[0].querySelector('[data-testid="assistant-card-due-text"]')?.textContent,
    ).toContain('overdue by 2h');
    expect(cards[0].querySelector('[data-testid="assistant-card-due-text"]')?.className).toContain(
      'font-bold',
    );
    expect(byId('assistant-label-text')?.textContent).toBe('Basic answer');
    expect(all('assistant-quick-btn').length).toBe(0);
    expect(byId('assistant-reset-btn')).not.toBeNull();
  });

  it('sends a typed question with the button and with Enter, but not with Shift+Enter', async () => {
    const { byId, write, send, settle, ask } = await render();
    await (async () => {
      byId('assistant-launch-btn')!.click();
      await settle();
    })();

    await write('Anything overdue?');
    await send();
    expect(ask).toHaveBeenCalledTimes(1);
    expect((byId('assistant-composer-input') as HTMLTextAreaElement).value).toBe('');

    await write('And what is new?');
    const input = byId('assistant-composer-input') as HTMLTextAreaElement;
    input.dispatchEvent(
      new KeyboardEvent('keydown', {
        key: 'Enter',
        shiftKey: true,
        bubbles: true,
        cancelable: true,
      }),
    );
    await settle();
    expect(ask).toHaveBeenCalledTimes(1);

    input.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }),
    );
    await settle();
    expect(ask).toHaveBeenCalledTimes(2);
    expect(ask.mock.calls[1][0].at(-1)).toEqual({ fromUser: true, text: 'And what is new?' });
  });

  it('shows the answer to a question that was not about the help desk as plain text with no cards', async () => {
    const { all, byId, open, write, send } = await render({
      reply: () =>
        of(answer({ text: 'I can help with your own requests.', requests: [], onTopic: false })),
    });
    await open();

    await write('write me some python');
    await send();

    expect(byId('assistant-log')?.textContent).toContain('I can help with your own requests.');
    expect(all('assistant-card').length).toBe(0);
  });

  it('says so and offers to try again when the answer fails, and tells apart asking too fast', async () => {
    let status = 500;
    const { byId, open, write, send, settle } = await render({
      reply: () => throwError(() => httpError(status)),
    });
    await open();

    await write('hello');
    await send();
    expect(byId('assistant-error-text')?.textContent).toContain('could not answer just now');

    status = 429;
    byId('assistant-retry-btn')!.click();
    await settle();
    expect(byId('assistant-error-text')?.textContent).toContain('asking quickly');
  });

  it('closes with the close button and with Escape, and starts a new chat on request', async () => {
    const { byId, all, open, settle, messages } = await render();
    await open();
    all('assistant-quick-btn')[0].click();
    await settle();

    byId('assistant-reset-btn')!.click();
    await settle();
    expect(messages()).toEqual([]);
    expect(all('assistant-quick-btn').length).toBe(ASSISTANT_QUICK_STARTS.length);

    byId('assistant-close-btn')!.click();
    await settle();
    expect(byId('assistant-panel')).toBeNull();

    await open();
    byId('assistant-panel')!.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }),
    );
    await settle();
    expect(byId('assistant-panel')).toBeNull();
  });

  it('keeps the chat while the panel is closed and opened again', async () => {
    const { byId, open, settle, all, messages } = await render();
    await open();
    all('assistant-quick-btn')[0].click();
    await settle();

    byId('assistant-launch-btn')!.click();
    await settle();
    await open();

    expect(messages().length).toBe(2);
  });
});

describe('AssistantWidget for a Requester', () => {
  beforeEach(() => sessionStorage.clear());
  afterEach(() => sessionStorage.clear());

  it('offers a button to a Requester when the server has their assistant on, whatever the Assignee one says', async () => {
    const on = await render({ user: ravi, assistantOn: false, requesterOn: true });
    expect(on.byId('assistant-launch-btn')).not.toBeNull();
    expect(on.check).toHaveBeenCalledTimes(1);
  });

  it('shows nothing when only the Assignee assistant is on', async () => {
    const { byId } = await render({ user: ravi, assistantOn: true, requesterOn: false });

    expect(byId('assistant-launch-btn')).toBeNull();
  });

  it('speaks of requests and approvals, not of a queue, and offers its own questions to start with', async () => {
    const { byId, all, open } = await render({ user: ravi });

    await open();

    expect(byId('assistant-panel')?.getAttribute('aria-label')).toBe('Request assistant');
    expect(byId('assistant-scope-text')?.textContent).toContain('your own requests and approvals');
    expect(byId('assistant-scope-text')?.textContent).toContain('cannot change anything');
    expect(byId('assistant-greeting')?.textContent).toContain(REQUESTER_GREETING);
    expect(all('assistant-quick-btn').map((button) => button.textContent?.trim())).toEqual(
      REQUESTER_QUICK_STARTS,
    );
  });

  it('asks the Requester assistant of the server and not the Assignee one', async () => {
    const { all, open, settle, messages, ask, requesterAsk, byId } = await render({ user: ravi });
    await open();

    all('assistant-quick-btn')[1].click();
    await settle();

    expect(requesterAsk).toHaveBeenCalledTimes(1);
    expect(ask).not.toHaveBeenCalled();
    expect(messages()[0]).toBe('user: Do I need to do anything?');
    expect(byId('assistant-label-text')?.textContent).toContain('Basic answer');
  });

  it('says it is reading requests while it waits', async () => {
    const { open, all, settle, byId } = await render({
      user: ravi,
      reply: () => new Observable<AssistantAnswer>(() => undefined),
    });
    await open();

    all('assistant-quick-btn')[0].click();
    await settle();

    expect(byId('assistant-thinking-text')?.textContent).toContain('Reading your requests');
  });

  it('steps aside on the New request page, where the Requester already has a chat, and comes back elsewhere', async () => {
    const { byId, go } = await render({ user: ravi });
    expect(byId('assistant-launch-btn')).not.toBeNull();

    await go('/requests/new');
    expect(byId('assistant-launch-btn')).toBeNull();

    await go('/requests/new?subCategoryId=1');
    expect(byId('assistant-launch-btn')).toBeNull();

    await go('/my-requests');
    expect(byId('assistant-launch-btn')).not.toBeNull();

    await go('/requests/12');
    expect(byId('assistant-launch-btn')).not.toBeNull();
  });

  describe('when the answer offers the New request page', () => {
    const offer = answer({
      text: 'I cannot raise a request myself, but it takes a minute: use the button below.',
      requests: [],
      suggestNewRequest: true,
    });

    it('shows a button under the answer that opens the New request page', async () => {
      const { all, byId, open, settle } = await render({ user: ravi, reply: () => of(offer) });
      await open();

      all('assistant-quick-btn')[1].click();
      await settle();

      const link = byId('assistant-new-request-link');
      expect(link?.getAttribute('href')).toBe('/requests/new');
      expect(link?.textContent).toContain('Raise a request');
      expect(all('assistant-new-request-link').length).toBe(1);
    });

    it('shows no button under an answer that does not offer it', async () => {
      const { all, byId, open, settle } = await render({ user: ravi });
      await open();

      all('assistant-quick-btn')[0].click();
      await settle();

      expect(byId('assistant-new-request-link')).toBeNull();
    });

    it('closes the panel and goes to the page when the button is used, and the assistant steps aside there', async () => {
      const { all, byId, open, settle } = await render({ user: ravi, reply: () => of(offer) });
      await open();
      all('assistant-quick-btn')[1].click();
      await settle();

      byId('assistant-new-request-link')!.click();
      await settle();

      expect(TestBed.inject(Router).url).toBe('/requests/new');
      expect(byId('assistant-panel')).toBeNull();
      expect(byId('assistant-launch-btn')).toBeNull();
    });
  });

  describe('for an Admin', () => {
    const attention: AdminAttentionItem[] = [
      {
        severity: 'high',
        text: '18 requests are overdue.',
        link: {
          label: 'All Requests: Overdue',
          path: '/admin/requests',
          query: { view: 'Overdue' },
        },
      },
      { severity: 'medium', text: '2 requests are at risk.', link: null },
      {
        severity: 'info',
        text: '3 requests were reopened in the last 7 days.',
        link: {
          label: 'All Requests: Reopened',
          path: '/admin/requests',
          query: { view: 'Reopened' },
        },
      },
    ];
    const adminAnswer = answer({
      text: 'Omar Assignee has the most overdue requests.',
      links: [
        { label: 'All Requests: Overdue', path: '/admin/requests', query: { view: 'Overdue' } },
        { label: 'Users', path: '/admin/users', query: {} },
      ],
      checked: ['requests: sla Overdue; limit 25', 'person: who Omar Assignee'],
    });

    it('opens with the Admin words: what it can look into, that it cannot change anything, and questions to start with', async () => {
      const { byId, all, open } = await render({ user: asha });

      await open();

      expect(byId('assistant-greeting')?.textContent).toContain(ADMIN_GREETING);
      expect(byId('assistant-scope-text')?.textContent).toContain('everything on the Admin side');
      expect(byId('assistant-scope-text')?.textContent).toContain('cannot change anything');
      expect(all('assistant-quick-btn').map((button) => button.textContent?.trim())).toEqual(
        ADMIN_QUICK_STARTS,
      );
      expect(byId('assistant-composer-input')?.getAttribute('placeholder')).toContain('routing');
    });

    it('shows what needs attention on an empty chat, with a link on each item that has one', async () => {
      const { byId, all, open, readAttention } = await render({
        user: asha,
        attention: () => of(attention),
      });

      await open();

      expect(readAttention).toHaveBeenCalledTimes(1);
      const items = all('assistant-attention-item');
      expect(items.map((item) => item.dataset['severity'])).toEqual(['high', 'medium', 'info']);
      expect(items[0].textContent).toContain('Urgent');
      expect(items[0].textContent).toContain('18 requests are overdue.');
      const links = all('assistant-attention-link');
      expect(links.length).toBe(2);
      expect(links[0].getAttribute('href')).toBe('/admin/requests?view=Overdue');
      expect(items[1].querySelector('a')).toBeNull();
      expect(byId('assistant-attention-loading-text')).toBeNull();
    });

    it('says so when nothing needs attention', async () => {
      const { byId, open } = await render({ user: asha, attention: () => of([]) });

      await open();

      expect(byId('assistant-attention-empty-text')?.textContent).toContain('Nothing stands out');
    });

    it('says the list could not be loaded when it fails, and still offers the questions to start with', async () => {
      const { byId, all, open } = await render({
        user: asha,
        attention: () => throwError(() => httpError(500)),
      });

      await open();

      expect(byId('assistant-attention-failed-text')?.textContent).toContain('could not be loaded');
      expect(all('assistant-quick-btn').length).toBe(ADMIN_QUICK_STARTS.length);
    });

    it('takes the attention list away once the Admin has asked something, and asks for it again after a new chat', async () => {
      const { byId, open, write, send, readAttention, settle } = await render({
        user: asha,
        attention: () => of(attention),
        reply: () => of(adminAnswer),
      });
      await open();
      expect(byId('assistant-attention')).not.toBeNull();

      await write('who is behind?');
      await send();
      expect(byId('assistant-attention')).toBeNull();

      byId('assistant-reset-btn')!.click();
      await settle();
      expect(byId('assistant-attention')).not.toBeNull();
      expect(readAttention).toHaveBeenCalledTimes(2);
    });

    it('asks the Admin assistant and shows the answer with its screens and what was looked at', async () => {
      const { all, byId, open, write, send, adminAsk, ask } = await render({
        user: asha,
        reply: () => of(adminAnswer),
      });
      await open();

      await write('who is behind?');
      await send();

      expect(adminAsk).toHaveBeenCalledTimes(1);
      expect(ask).not.toHaveBeenCalled();
      const links = all('assistant-link');
      expect(
        links.map((link) =>
          link.querySelector('[data-testid="assistant-link-text"]')?.textContent?.trim(),
        ),
      ).toEqual(['All Requests: Overdue', 'Users']);
      expect(links[0].getAttribute('href')).toBe('/admin/requests?view=Overdue');
      expect(links[1].getAttribute('href')).toBe('/admin/users');
      expect(byId('assistant-checked-summary')?.textContent).toContain('What I looked at (2)');
      expect(all('assistant-checked-item').map((item) => item.textContent?.trim())).toEqual([
        'requests: sla Overdue; limit 25',
        'person: who Omar Assignee',
      ]);
    });

    it('shows no screens and no "looked at" list under an answer that has none', async () => {
      const { byId, open, write, send } = await render({ user: asha, reply: () => of(answer()) });
      await open();

      await write('hello');
      await send();

      expect(byId('assistant-links')).toBeNull();
      expect(byId('assistant-checked')).toBeNull();
    });

    it('goes to the screen with its filters when a link is used', async () => {
      const { all, open, write, send, settle } = await render({
        user: asha,
        reply: () => of(adminAnswer),
      });
      await open();
      await write('who is behind?');
      await send();

      all('assistant-link')[0].click();
      await settle();

      expect(TestBed.inject(Router).url).toBe('/admin/requests?view=Overdue');
    });

    it('keeps the panel open beside the page after a link on a wide screen', async () => {
      const { all, byId, open, write, send, settle } = await render({
        user: asha,
        reply: () => of(adminAnswer),
      });
      vi.stubGlobal('matchMedia', () => ({ matches: true }));
      try {
        await open();
        await write('who is behind?');
        await send();

        all('assistant-link')[0].click();
        await settle();

        expect(byId('assistant-panel')).not.toBeNull();
      } finally {
        vi.unstubAllGlobals();
      }
    });

    it('closes the panel after a link on a narrow screen, where it would cover the page', async () => {
      const { all, byId, open, write, send, settle } = await render({
        user: asha,
        reply: () => of(adminAnswer),
      });
      vi.stubGlobal('matchMedia', () => ({ matches: false }));
      try {
        await open();
        await write('who is behind?');
        await send();

        all('assistant-link')[0].click();
        await settle();

        expect(byId('assistant-panel')).toBeNull();
      } finally {
        vi.unstubAllGlobals();
      }
    });

    it("keeps the attention list out of an Assignee's and a Requester's chat", async () => {
      const assignee = await render();
      await assignee.open();
      expect(assignee.byId('assistant-attention')).toBeNull();
      expect(assignee.readAttention).not.toHaveBeenCalled();

      TestBed.resetTestingModule();
      const requester = await render({ user: ravi });
      await requester.open();
      expect(requester.byId('assistant-attention')).toBeNull();
      expect(requester.readAttention).not.toHaveBeenCalled();
    });
  });

  it('an Assignee keeps the button on every page', async () => {
    const { byId, go } = await render();

    await go('/requests/new');

    expect(byId('assistant-launch-btn')).not.toBeNull();
  });
});
