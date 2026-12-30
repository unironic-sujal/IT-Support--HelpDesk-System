import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, Subject, of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { ReplyDraft } from '../../core/api/ai.models';
import { AiService } from '../../core/api/ai.service';
import { ReplyDraftBar } from './reply-draft-bar';

const draft = (over: Partial<ReplyDraft> = {}): ReplyDraft => ({
  text: 'Hi Ravi,\n\nThanks for your request.\n\nThanks,\nSam',
  source: 'basic',
  label: 'Basic draft',
  interactionId: 9,
  ...over,
});

const httpError = (status: number) =>
  new HttpErrorResponse({ status, error: { status, title: 'x', detail: 'x' } });

function setup(options: { reply?: () => Observable<ReplyDraft>; blocked?: boolean } = {}) {
  const replyDraft = vi.fn(options.reply ?? (() => of(draft())));
  TestBed.configureTestingModule({ providers: [{ provide: AiService, useValue: { replyDraft } }] });
  const fixture: ComponentFixture<ReplyDraftBar> = TestBed.createComponent(ReplyDraftBar);
  fixture.componentRef.setInput('requestId', 12);
  fixture.componentRef.setInput('blocked', options.blocked ?? false);
  const drafted = vi.fn();
  fixture.componentInstance.drafted.subscribe(drafted);
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  const byId = (id: string) => element.querySelector<HTMLElement>(`[data-testid="${id}"]`);
  const settle = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  const open = async () => {
    byId('reply-draft-toggle-btn')!.click();
    await settle();
  };
  const hint = async (value: string) => {
    const input = byId('reply-draft-hint-input') as HTMLInputElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await settle();
  };
  const write = async () => {
    byId('reply-draft-write-btn')!.click();
    await settle();
  };
  return { fixture, replyDraft, drafted, byId, settle, open, hint, write };
}

describe('ReplyDraftBar', () => {
  it('offers only the button until it is opened', async () => {
    const { byId, open } = setup();
    expect(byId('reply-draft-panel')).toBeNull();
    await open();
    expect(byId('reply-draft-panel')).not.toBeNull();
    expect(byId('reply-draft-hint-input')!.getAttribute('maxlength')).toBe('300');
  });

  it('asks without a hint when none is written and hands the draft back', async () => {
    const { replyDraft, drafted, byId, open, write } = setup();
    await open();
    await write();

    expect(replyDraft).toHaveBeenCalledWith(12, null);
    expect(drafted).toHaveBeenCalledWith(draft());
    expect(byId('reply-draft-panel')).toBeNull();
  });

  it('sends the hint trimmed', async () => {
    const { replyDraft, open, hint, write } = setup();
    await open();
    await hint('  ask them to restart  ');
    await write();
    expect(replyDraft).toHaveBeenCalledWith(12, 'ask them to restart');
  });

  it('treats a hint of only spaces as no hint', async () => {
    const { replyDraft, open, hint, write } = setup();
    await open();
    await hint('   ');
    await write();
    expect(replyDraft).toHaveBeenCalledWith(12, null);
  });

  it('does not write while the reply box holds the person own words', async () => {
    const { replyDraft, byId, open, write } = setup({ blocked: true });
    await open();
    expect(byId('reply-draft-blocked-text')).not.toBeNull();
    expect(byId('reply-draft-write-btn')!.hasAttribute('disabled')).toBe(true);

    await write();
    expect(replyDraft).not.toHaveBeenCalled();
  });

  it('cannot be asked twice while it is working', async () => {
    const pending = new Subject<ReplyDraft>();
    const { replyDraft, drafted, byId, open, settle } = setup({ reply: () => pending });
    await open();
    byId('reply-draft-write-btn')!.click();
    await settle();
    expect(byId('reply-draft-write-btn')!.textContent).toContain('Writing the draft');

    byId('reply-draft-write-btn')!.click();
    expect(replyDraft).toHaveBeenCalledTimes(1);

    pending.next(draft());
    pending.complete();
    await settle();
    expect(drafted).toHaveBeenCalledTimes(1);
  });

  it('leaves the draft out when the person started to write in the meantime', async () => {
    const pending = new Subject<ReplyDraft>();
    const { fixture, drafted, byId, open, settle } = setup({ reply: () => pending });
    await open();
    byId('reply-draft-write-btn')!.click();
    fixture.componentRef.setInput('blocked', true);
    await settle();

    pending.next(draft());
    pending.complete();
    await settle();

    expect(drafted).not.toHaveBeenCalled();
    expect(byId('reply-draft-note-text')!.textContent).toContain('You started to write');
  });

  it('starts over when another request is shown', async () => {
    const pending = new Subject<ReplyDraft>();
    const { fixture, drafted, byId, open, hint, settle } = setup({ reply: () => pending });
    await open();
    await hint('ask them to restart');
    byId('reply-draft-write-btn')!.click();
    fixture.componentRef.setInput('requestId', 13);
    await settle();
    pending.next(draft());
    await settle();

    expect(drafted).not.toHaveBeenCalled();
    expect(byId('reply-draft-panel')).toBeNull();
    await open();
    expect((byId('reply-draft-hint-input') as HTMLInputElement).value).toBe('');
  });

  it.each([
    [429, 'many times'],
    [404, 'not available'],
    [409, 'not available'],
    [500, 'could not be made'],
  ])('says so when the answer is %i and hands back nothing', async (status, text) => {
    const { drafted, byId, open, write } = setup({
      reply: () => throwError(() => httpError(status)),
    });
    await open();
    await write();

    expect(byId('reply-draft-note-text')!.textContent).toContain(text);
    expect(drafted).not.toHaveBeenCalled();
    expect(byId('reply-draft-panel')).not.toBeNull();
  });
});
