import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { AiFeatures, ReplyDraft } from '../../core/api/ai.models';
import { AiService } from '../../core/api/ai.service';
import { RequestAction, RequestComment, RequestDetail } from '../../core/api/requests.models';
import { RequestsService } from '../../core/api/requests.service';
import { AuthService } from '../../core/auth/auth.service';
import { ConversationPanel } from './conversation-panel';

const request = (actions: RequestAction[]): RequestDetail =>
  ({ id: 12, reference: 'IT-000012', actions, rowVersion: 'AAAAAAAAB9E=' }) as RequestDetail;

const staff = request(['Comment', 'AddInternalNote']);
const requester = request(['Comment']);

const comment = (id: number, over: Partial<RequestComment> = {}): RequestComment => ({
  id,
  authorId: 1,
  authorName: 'Ravi Requester',
  authorRole: 'Requester',
  body: `Message ${id}`,
  isInternal: false,
  createdAt: '2026-12-08T14:30:00Z',
  kind: 'Reply',
  holdReason: null,
  ...over,
});

const draft = (over: Partial<ReplyDraft> = {}): ReplyDraft => ({
  text: 'Hi Ravi,\n\nThanks for your request.\n\nThanks,\nSam',
  source: 'basic',
  label: 'Basic draft',
  interactionId: 9,
  ...over,
});

function setup(
  options: {
    detail?: RequestDetail;
    comments?: RequestComment[];
    workbench?: boolean;
    viewerId?: number;
  } = {},
) {
  const addComment = vi.fn((_id: number, body: string, isInternal: boolean) =>
    of(comment(100, { body, isInternal, authorRole: 'Assignee' })),
  );
  const replyDraft = vi.fn(() => of(draft()));
  const features: AiFeatures = {
    intake: true,
    assigneeSuggestion: true,
    workbench: options.workbench ?? true,
    digest: true,
    assistant: false,
    requesterAssistant: false,
    adminAssistant: false,
  };
  TestBed.configureTestingModule({
    providers: [
      {
        provide: RequestsService,
        useValue: { getComments: () => of(options.comments ?? []), addComment },
      },
      {
        provide: AiService,
        useValue: { features: () => of(features), replyDraft, catchUp: vi.fn() },
      },
      { provide: AuthService, useValue: { user: () => ({ id: options.viewerId ?? 99 }) } },
    ],
  });
  const fixture: ComponentFixture<ConversationPanel> = TestBed.createComponent(ConversationPanel);
  fixture.componentRef.setInput('request', options.detail ?? staff);
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  const byId = (id: string) => element.querySelector<HTMLElement>(`[data-testid="${id}"]`);
  const settle = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  const box = () => byId('comment-input') as HTMLTextAreaElement;
  const type = async (value: string) => {
    box().value = value;
    box().dispatchEvent(new Event('input'));
    await settle();
  };
  const draftNow = async () => {
    (element.querySelector('[data-testid="reply-draft-toggle-btn"]') as HTMLElement).click();
    await settle();
    (element.querySelector('[data-testid="reply-draft-write-btn"]') as HTMLElement).click();
    await settle();
  };
  const post = async () => {
    byId('post-comment-btn')!.click();
    await settle();
  };
  const all = (id: string) => Array.from(element.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`));
  return { fixture, element, byId, all, box, type, draftNow, post, settle, addComment, replyDraft };
}

const three = [comment(1), comment(2), comment(3)];

describe('ConversationPanel with the staff help', () => {
  it('offers the catch-up from three messages on, to staff only', async () => {
    const few = setup({ comments: [comment(1), comment(2)] });
    await few.settle();
    expect(few.element.querySelector('app-catch-up')).toBeNull();
    TestBed.resetTestingModule();

    const enough = setup({ comments: three });
    await enough.settle();
    expect(enough.element.querySelector('app-catch-up')).not.toBeNull();
    TestBed.resetTestingModule();

    const asRequester = setup({ detail: requester, comments: three });
    await asRequester.settle();
    expect(asRequester.element.querySelector('app-catch-up')).toBeNull();
    expect(asRequester.element.querySelector('app-reply-draft-bar')).toBeNull();
  });

  it('offers nothing when the help is switched off', async () => {
    const { element, settle } = setup({ comments: three, workbench: false });
    await settle();
    expect(element.querySelector('app-catch-up')).toBeNull();
    expect(element.querySelector('app-reply-draft-bar')).toBeNull();
  });

  it('puts the draft in the reply box and says it is a draft, without posting', async () => {
    const { byId, box, draftNow, addComment, replyDraft } = setup();
    await draftNow();

    expect(replyDraft).toHaveBeenCalledWith(12, null);
    expect(box().value).toBe(draft().text);
    expect(byId('comment-draft-note-text')!.textContent).toContain('Basic draft');
    expect(addComment).not.toHaveBeenCalled();
  });

  it('sends the draft id when the draft is posted as a public reply, then forgets it', async () => {
    const { byId, draftNow, post, type, addComment } = setup();
    await draftNow();
    await type(draft().text + ' Edited.');
    await post();

    expect(addComment).toHaveBeenCalledWith(12, draft().text + ' Edited.', false, 9);
    expect(byId('comment-draft-note-text')).toBeNull();

    await type('A later reply');
    await post();
    expect(addComment).toHaveBeenLastCalledWith(12, 'A later reply', false, null);
  });

  it('does not send the draft id for an internal note', async () => {
    const { byId, draftNow, post, addComment, settle } = setup();
    await draftNow();
    byId('comment-internal-tab-btn')!.click();
    await settle();
    await post();

    expect(addComment).toHaveBeenCalledWith(12, draft().text, true, null);
  });

  it('forgets the draft when the box is emptied', async () => {
    const { byId, draftNow, type } = setup();
    await draftNow();
    expect(byId('comment-draft-note-text')).not.toBeNull();

    await type('');
    expect(byId('comment-draft-note-text')).toBeNull();
  });

  it('does not offer a draft over words the person wrote, but does over an earlier draft', async () => {
    const { element, type, settle } = setup();
    await type('My own words');
    (element.querySelector('[data-testid="reply-draft-toggle-btn"]') as HTMLElement).click();
    await settle();
    expect(
      (element.querySelector('[data-testid="reply-draft-write-btn"]') as HTMLButtonElement)
        .disabled,
    ).toBe(true);
    expect(element.querySelector('[data-testid="reply-draft-blocked-text"]')).not.toBeNull();

    await type('');
    expect(
      (element.querySelector('[data-testid="reply-draft-write-btn"]') as HTMLButtonElement)
        .disabled,
    ).toBe(false);
    (element.querySelector('[data-testid="reply-draft-write-btn"]') as HTMLElement).click();
    await settle();
    // A second draft may replace the first, because the box holds a draft and not the person's words.
    (element.querySelector('[data-testid="reply-draft-toggle-btn"]') as HTMLElement).click();
    await settle();
    expect(
      (element.querySelector('[data-testid="reply-draft-write-btn"]') as HTMLButtonElement)
        .disabled,
    ).toBe(false);
  });

  it('does not offer a draft on the internal note tab', async () => {
    const { byId, element, settle } = setup();
    byId('comment-internal-tab-btn')!.click();
    await settle();
    expect(element.querySelector('app-reply-draft-bar')).toBeNull();
  });
});

const minutesAgo = (minutes: number) => new Date(Date.now() - minutes * 60_000).toISOString();

describe('ConversationPanel as a chat', () => {
  it('puts what the viewer wrote on the right in the main colour, and what others wrote on the left', async () => {
    const { all, settle } = setup({
      viewerId: 5,
      comments: [
        comment(1, { authorId: 5, authorName: 'Sam Assignee', authorRole: 'Assignee', createdAt: minutesAgo(30) }),
        comment(2, { authorId: 6, authorName: 'Ravi Requester', createdAt: minutesAgo(20) }),
      ],
    });
    await settle();

    const items = all('comment-item');
    expect(items.map((item) => item.dataset['mine'])).toEqual(['true', 'false']);
    expect(items[0].classList.contains('flex-row-reverse')).toBe(true);
    expect(items[1].classList.contains('flex-row-reverse')).toBe(false);
    const bubbles = all('comment-bubble');
    expect(bubbles[0].classList.contains('bg-primary')).toBe(true);
    expect(bubbles[1].classList.contains('bg-primary')).toBe(false);
  });

  it('shows one avatar and one visible name for a run of messages, and keeps the name for screen readers on the rest', async () => {
    const { all, element, settle } = setup({
      viewerId: 5,
      comments: [
        comment(1, { createdAt: minutesAgo(30) }),
        comment(2, { createdAt: minutesAgo(29) }),
        comment(3, { createdAt: minutesAgo(28) }),
      ],
    });
    await settle();

    expect(element.querySelectorAll('app-avatar')).toHaveLength(1);
    const names = all('comment-author-text');
    expect(names).toHaveLength(3);
    expect(names.map((name) => name.parentElement!.classList.contains('sr-only'))).toEqual([false, true, true]);
    expect(all('comment-item')).toHaveLength(3);
    expect(all('comment-body-text').map((body) => body.textContent?.trim())).toEqual(['Message 1', 'Message 2', 'Message 3']);
  });

  it('shows a divider for each day', async () => {
    const { all, settle } = setup({
      comments: [
        comment(1, { createdAt: minutesAgo(60 * 24 * 3) }),
        comment(2, { createdAt: minutesAgo(0) }),
      ],
    });
    await settle();

    expect(all('comment-day-text').length).toBeGreaterThanOrEqual(2);
    expect(all('comment-day-text').at(-1)!.textContent).toContain('Today');
  });

  it('shows the words of a hold as a card that says who put the request on hold and why, not as one more reply', async () => {
    const { all, byId, element, settle } = setup({
      comments: [
        comment(1, {
          authorId: 7,
          authorName: 'Sam Assignee',
          authorRole: 'Assignee',
          body: 'waiting for admin to approve',
          kind: 'OnHold',
          holdReason: 'Approval',
          createdAt: minutesAgo(5),
        }),
      ],
    });
    await settle();

    const card = all('comment-item')[0];
    expect(card.dataset['kind']).toBe('OnHold');
    expect(card.dataset['mine']).toBeUndefined();
    expect(byId('comment-event-title-text')!.textContent).toContain('Sam Assignee');
    expect(byId('comment-event-title-text')!.textContent).toContain('put this request on hold');
    expect(byId('comment-event-reason-chip')!.textContent).toContain('Waiting for an Admin to approve');
    expect(byId('comment-body-text')!.textContent).toContain('waiting for admin to approve');
    expect(element.querySelector('[data-testid="comment-bubble"]')).toBeNull();
    expect(byId('comment-internal-chip')).toBeNull();
  });

  it('says what each reason for a hold is', async () => {
    const reasons = [
      ['Information', 'Waiting for information from the requester'],
      ['ThirdParty', 'Waiting for a third party'],
      ['Approval', 'Waiting for an Admin to approve'],
    ] as const;

    for (const [reason, label] of reasons) {
      const { byId, settle } = setup({ comments: [comment(1, { kind: 'OnHold', holdReason: reason })] });
      await settle();
      expect(byId('comment-event-reason-chip')!.textContent).toContain(label);
      TestBed.resetTestingModule();
    }
  });

  it('shows a resolution and a rejection as their own cards, and says a rejection closes the request', async () => {
    const { all, byId, settle } = setup({
      comments: [
        comment(1, { authorName: 'Sam Assignee', kind: 'Resolution', body: 'Updated the firmware.', createdAt: minutesAgo(10) }),
        comment(2, { authorName: 'Asha Admin', kind: 'Rejection', body: 'No budget this quarter.', createdAt: minutesAgo(5) }),
      ],
    });
    await settle();

    const cards = all('comment-item');
    expect(cards.map((card) => card.dataset['kind'])).toEqual(['Resolution', 'Rejection']);
    const titles = all('comment-event-title-text').map((title) => title.textContent!.replace(/\s+/g, ' ').trim());
    expect(titles).toEqual(['Sam Assignee resolved this request', 'Asha Admin rejected this request']);
    expect(byId('comment-event-note-text')!.textContent).toContain('cannot be reopened');
    expect(all('comment-body-text').map((body) => body.textContent?.trim())).toEqual(['Updated the firmware.', 'No budget this quarter.']);
  });

  it('shows an approval and a reopening as cards that say who did it, and a reopening reads as the Requester coming back', async () => {
    const { all, settle } = setup({
      comments: [
        comment(1, { authorName: 'Asha Admin', authorRole: 'Admin', kind: 'Approval', body: 'Go ahead, the budget is cleared.', createdAt: minutesAgo(10) }),
        comment(2, { authorName: 'Ravi Requester', kind: 'Reopening', body: 'It still will not boot.', createdAt: minutesAgo(5) }),
      ],
    });
    await settle();

    expect(all('comment-item').map((card) => card.dataset['kind'])).toEqual(['Approval', 'Reopening']);
    const titles = all('comment-event-title-text').map((title) => title.textContent!.replace(/\s+/g, ' ').trim());
    expect(titles).toEqual(['Asha Admin approved this request', 'Ravi Requester reopened this request']);
    expect(all('comment-body-text').map((body) => body.textContent?.trim())).toEqual(['Go ahead, the budget is cleared.', 'It still will not boot.']);
    expect(all('comment-event-reason-chip')).toHaveLength(0);
    expect(all('comment-bubble')).toHaveLength(0);
  });

  it('keeps the Internal note label on every note, in yellow', async () => {
    const { all, settle } = setup({
      comments: [
        comment(1, { authorId: 7, isInternal: true, createdAt: minutesAgo(3) }),
        comment(2, { authorId: 7, isInternal: true, createdAt: minutesAgo(2) }),
      ],
    });
    await settle();

    expect(all('comment-internal-chip')).toHaveLength(2);
    expect(all('comment-bubble').every((bubble) => bubble.classList.contains('bg-warning-container'))).toBe(true);
  });

  it('posts with Ctrl+Enter', async () => {
    const { box, type, addComment, settle } = setup();
    await type('Sending with the keyboard');

    box().dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', ctrlKey: true, bubbles: true }));
    await settle();

    expect(addComment).toHaveBeenCalledWith(12, 'Sending with the keyboard', false, null);
  });
});
