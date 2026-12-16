import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { AiFeatures, ReplyDraft } from '../../core/api/ai.models';
import { AiService } from '../../core/api/ai.service';
import { RequestAction, RequestComment, RequestDetail } from '../../core/api/requests.models';
import { RequestsService } from '../../core/api/requests.service';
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
  options: { detail?: RequestDetail; comments?: RequestComment[]; workbench?: boolean } = {},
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
  return { fixture, element, byId, box, type, draftNow, post, settle, addComment, replyDraft };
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
