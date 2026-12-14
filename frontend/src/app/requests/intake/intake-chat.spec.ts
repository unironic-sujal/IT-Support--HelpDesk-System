import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { Observable, Subject, of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { IntakeAnswer, IntakeDraft, IntakeMessage } from '../../core/api/ai.models';
import { AiService } from '../../core/api/ai.service';
import { SubCategory } from '../../core/api/requests.models';
import { INTAKE_GREETING, INTAKE_MAX_MESSAGES, IntakeChat, IntakeHandover } from './intake-chat';

const hardware: SubCategory = {
  id: 1,
  name: 'Hardware',
  description: 'Laptops and screens.',
  defaultPriority: 'Medium',
  minimumPriority: 'Low',
  slaTargetMinutes: 1440,
  requiresApproval: false,
  assetTagRule: 'Required',
  deviceTypeRule: 'Required',
  requiresTargetSystem: false,
  requiresVpnDetails: false,
};

const emptyDraft: IntakeDraft = {
  subCategoryId: null,
  subCategoryName: null,
  title: null,
  description: null,
  assetTag: null,
  deviceType: null,
  targetSystem: null,
  vpnStartDate: null,
  vpnDurationMonths: null,
  vpnReason: null,
};

const answer = (over: Partial<IntakeAnswer> = {}): IntakeAnswer => ({
  reply: 'What is the asset tag on the laptop?',
  ready: false,
  missing: [{ field: 'assetTag', label: 'Asset tag' }],
  draft: {
    ...emptyDraft,
    subCategoryId: 1,
    subCategoryName: 'Hardware',
    title: 'Laptop will not boot',
    description: 'My laptop will not boot.',
  },
  source: 'basic',
  label: 'Basic assistant',
  interactionId: 41,
  ...over,
});

const httpError = (status: number) =>
  new HttpErrorResponse({ status, error: { status, title: 'x', detail: 'x' } });

async function render(
  intake: (messages: IntakeMessage[], interactionId: number | null) => Observable<IntakeAnswer>,
) {
  const call = vi.fn(intake);
  await TestBed.configureTestingModule({
    imports: [IntakeChat],
    providers: [{ provide: AiService, useValue: { intake: call } }],
  }).compileComponents();

  const fixture = TestBed.createComponent(IntakeChat);
  fixture.componentRef.setInput('subCategories', [hardware]);
  const handovers: IntakeHandover[] = [];
  const events = { unavailable: 0, form: 0 };
  fixture.componentInstance.useDraft.subscribe((value) => handovers.push(value));
  fixture.componentInstance.unavailable.subscribe(() => events.unavailable++);
  fixture.componentInstance.useForm.subscribe(() => events.form++);
  fixture.detectChanges();
  await fixture.whenStable();

  const element = fixture.nativeElement as HTMLElement;
  const byId = (id: string) => element.querySelector<HTMLElement>(`[data-testid="${id}"]`);
  const all = (id: string) =>
    Array.from(element.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`));
  const settle = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  const write = async (text: string) => {
    const input = byId('intake-composer-input') as HTMLTextAreaElement;
    input.value = text;
    input.dispatchEvent(new Event('input'));
    await settle();
  };
  const press = async () => {
    (byId('intake-send-btn') as HTMLButtonElement).click();
    await settle();
  };
  const say = async (text: string) => {
    await write(text);
    await press();
  };
  const messages = () =>
    all('intake-message').map(
      (line) =>
        `${line.dataset['role']}: ${line.querySelector('[data-testid="intake-message-text"]')?.textContent?.trim()}`,
    );

  return {
    fixture,
    element,
    byId,
    all,
    write,
    press,
    say,
    settle,
    messages,
    call,
    handovers,
    events,
  };
}

describe('IntakeChat', () => {
  it('starts with a greeting, the quick starts and a send button that waits for a message', async () => {
    const { byId, all, call, write } = await render(() => of(answer()));

    expect(byId('intake-chat-log')?.textContent).toContain(INTAKE_GREETING);
    expect(all('intake-quick-btn').map((button) => button.textContent?.trim())).toEqual([
      'My laptop is not working',
      'I need VPN access',
      'I forgot my password',
    ]);
    expect((byId('intake-send-btn') as HTMLButtonElement).disabled).toBe(true);
    expect(byId('intake-how-card')).not.toBeNull();
    expect(byId('intake-draft-card')).toBeNull();

    await write('   ');
    expect((byId('intake-send-btn') as HTMLButtonElement).disabled).toBe(true);
    expect(call).not.toHaveBeenCalled();
  });

  it('sends the whole chat, shows the reply and the draft, and keeps the chat id for the next turn', async () => {
    const replies = [
      answer(),
      answer({ reply: 'Thanks. Anything else?', ready: true, missing: [], interactionId: 42 }),
    ];
    const { say, messages, call, byId } = await render(() => of(replies.shift()!));

    await say('My laptop will not boot');
    expect(call).toHaveBeenLastCalledWith(
      [{ role: 'user', text: 'My laptop will not boot' }],
      null,
    );
    expect(messages()).toEqual([
      'user: My laptop will not boot',
      'assistant: What is the asset tag on the laptop?',
    ]);
    expect(byId('intake-draft-card')).not.toBeNull();
    expect(byId('intake-how-card')).toBeNull();
    expect(byId('intake-draft-label-text')?.textContent?.trim()).toBe('Basic assistant');

    await say('LT-4521');
    expect(call).toHaveBeenLastCalledWith(
      [
        { role: 'user', text: 'My laptop will not boot' },
        { role: 'assistant', text: 'What is the asset tag on the laptop?' },
        { role: 'user', text: 'LT-4521' },
      ],
      41,
    );
    expect(byId('intake-draft-ready-text')).not.toBeNull();
  });

  it('clears the box and blocks a second send while the assistant is thinking', async () => {
    const pending = new Subject<IntakeAnswer>();
    const { say, write, byId, call, settle } = await render(() => pending);

    await say('My laptop will not boot');
    expect(byId('intake-thinking-text')).not.toBeNull();
    expect((byId('intake-composer-input') as HTMLTextAreaElement).value).toBe('');

    await write('Another message');
    expect((byId('intake-send-btn') as HTMLButtonElement).disabled).toBe(true);

    pending.next(answer());
    pending.complete();
    await settle();
    expect(byId('intake-thinking-text')).toBeNull();
    expect(call).toHaveBeenCalledTimes(1);
  });

  it('sends on Enter and leaves Shift+Enter alone', async () => {
    const { write, byId, call, settle } = await render(() => of(answer()));
    const input = () => byId('intake-composer-input') as HTMLTextAreaElement;

    await write('first line');
    input().dispatchEvent(
      new KeyboardEvent('keydown', {
        key: 'Enter',
        shiftKey: true,
        bubbles: true,
        cancelable: true,
      }),
    );
    await settle();
    expect(call).not.toHaveBeenCalled();

    const enter = new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true });
    input().dispatchEvent(enter);
    await settle();
    expect(enter.defaultPrevented).toBe(true);
    expect(call).toHaveBeenCalledTimes(1);
  });

  it('sends a quick start as the first message', async () => {
    const { all, call, settle } = await render(() => of(answer()));

    all('intake-quick-btn')[1].click();
    await settle();

    expect(call).toHaveBeenCalledWith([{ role: 'user', text: 'I need VPN access' }], null);
  });

  it('counts the characters and stops the box at 1,000', async () => {
    const { byId, write } = await render(() => of(answer()));

    await write('hello');
    expect(byId('intake-counter-text')?.textContent?.trim()).toBe('5 / 1000');
    expect((byId('intake-composer-input') as HTMLTextAreaElement).maxLength).toBe(1000);
  });

  it('says what went wrong, keeps the message, and tries again with the same chat', async () => {
    let fail = true;
    const { say, byId, call, settle, messages } = await render(() =>
      fail ? throwError(() => httpError(500)) : of(answer()),
    );

    await say('My laptop will not boot');
    expect(byId('intake-error-text')?.textContent).toContain('could not answer');
    expect(messages()).toEqual(['user: My laptop will not boot']);

    fail = false;
    (byId('intake-retry-btn') as HTMLButtonElement).click();
    await settle();

    expect(byId('intake-error')).toBeNull();
    expect(call).toHaveBeenCalledTimes(2);
    expect(call.mock.calls[1][0]).toEqual([{ role: 'user', text: 'My laptop will not boot' }]);
    expect(messages()).toHaveLength(2);
  });

  it('tells the Requester to wait a minute after too many messages', async () => {
    const { say, byId } = await render(() => throwError(() => httpError(429)));

    await say('My laptop will not boot');

    expect(byId('intake-error-text')?.textContent).toContain('Wait a minute');
  });

  it('offers the form from an error, and reports that the assistant is off on a 404', async () => {
    const first = await render(() => throwError(() => httpError(500)));
    await first.say('hello');
    (first.byId('intake-error-form-btn') as HTMLButtonElement).click();
    expect(first.events.form).toBe(1);
    TestBed.resetTestingModule();

    const second = await render(() => throwError(() => httpError(404)));
    await second.say('hello');
    expect(second.events.unavailable).toBe(1);
    expect(second.byId('intake-error')).toBeNull();
  });

  it('starts over: the chat, the draft and the chat id are gone, and a late answer is ignored', async () => {
    const pending = new Subject<IntakeAnswer>();
    const { say, byId, settle, call, messages } = await render(() => pending);

    await say('My laptop will not boot');
    (byId('intake-reset-btn') as HTMLButtonElement).click();
    await settle();
    pending.next(answer());
    await settle();

    expect(messages()).toEqual([]);
    expect(byId('intake-draft-card')).toBeNull();
    expect(byId('intake-reset-btn')).toBeNull();
    expect(byId('intake-quick-starts')).not.toBeNull();

    await say('My monitor is black');
    expect(call).toHaveBeenLastCalledWith([{ role: 'user', text: 'My monitor is black' }], null);
  });

  it('stops taking messages when the chat is as long as the server allows', async () => {
    const { say, byId, call } = await render(() => of(answer()));

    for (let turn = 0; turn < INTAKE_MAX_MESSAGES / 2; turn++) {
      await say(`message ${turn}`);
    }

    expect(call).toHaveBeenCalledTimes(INTAKE_MAX_MESSAGES / 2);
    expect(byId('intake-limit-text')).not.toBeNull();
    expect((byId('intake-composer-input') as HTMLTextAreaElement).disabled).toBe(true);
    expect((byId('intake-send-btn') as HTMLButtonElement).disabled).toBe(true);
  });

  it('hands the draft and the chat id to the form, and not before there is a sub-category', async () => {
    const { say, byId, settle, handovers } = await render(() => of(answer()));

    await say('My laptop will not boot');
    (byId('intake-use-draft-btn') as HTMLButtonElement).click();
    await settle();

    expect(handovers).toHaveLength(1);
    expect(handovers[0].interactionId).toBe(41);
    expect(handovers[0].draft.subCategoryId).toBe(1);
  });

  it('keeps the hand-over button off while the assistant has no sub-category yet', async () => {
    const { say, byId, handovers, settle } = await render(() => of(answer({ draft: emptyDraft })));

    await say('Hello');
    expect((byId('intake-use-draft-btn') as HTMLButtonElement).disabled).toBe(true);
    (byId('intake-use-draft-btn') as HTMLButtonElement).click();
    await settle();
    expect(handovers).toHaveLength(0);
  });

  it('shows the rules that come with the chosen sub-category', async () => {
    const { say, byId } = await render(() => of(answer()));

    await say('My laptop will not boot');

    expect(byId('intake-draft-subcategory-text')?.textContent?.trim()).toBe('Hardware');
    expect(byId('intake-draft-priority-badge')).not.toBeNull();
    expect(byId('intake-draft-sla-text')?.textContent?.trim()).toBeTruthy();
    expect(byId('intake-draft-approval-text')?.textContent).toContain('No manager approval');
  });
});
