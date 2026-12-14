import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, Subject, of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { Digest, DigestDays } from '../core/api/ai.models';
import { AiService } from '../core/api/ai.service';
import { DigestCard } from './digest-card';

const digest = (over: Partial<Digest> = {}): Digest => ({
  days: 7,
  generatedAt: '2026-12-14T09:00:00Z',
  headline: '12 requests were raised in the last 7 days.',
  highlights: ['Resolution got faster.', 'Hardware was the busiest area.'],
  watch: ['2 open requests are past their deadline.'],
  themes: ['Slow first reply'],
  numbers: [
    { label: 'Raised in the period', value: '12, against 9 in the period before' },
    { label: 'Resolved in the period', value: '10' },
  ],
  source: 'basic',
  label: 'Basic digest',
  interactionId: 5,
  ...over,
});

const httpError = (status: number) =>
  new HttpErrorResponse({ status, error: { status, title: 'x', detail: 'x' } });

function setup(reply: (days: DigestDays) => Observable<Digest> = () => of(digest())) {
  const call = vi.fn(reply);
  TestBed.configureTestingModule({
    providers: [{ provide: AiService, useValue: { digest: call } }],
  });
  const fixture: ComponentFixture<DigestCard> = TestBed.createComponent(DigestCard);
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  const byId = (id: string) => element.querySelector<HTMLElement>(`[data-testid="${id}"]`);
  const all = (id: string) =>
    Array.from(element.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`));
  const texts = (id: string) =>
    all(id).map((item) => item.textContent!.replace(/\s+/g, ' ').trim());
  const settle = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  const write = async () => {
    byId('digest-write-btn')!.click();
    await settle();
  };
  return { fixture, call, byId, all, texts, settle, write };
}

describe('DigestCard', () => {
  it('writes nothing until it is asked, for the last 7 days by default', () => {
    const { byId, call } = setup();

    expect(byId('digest-result')).toBeNull();
    expect(byId('digest-days-7-btn')!.getAttribute('aria-pressed')).toBe('true');
    expect(byId('digest-days-30-btn')!.getAttribute('aria-pressed')).toBe('false');
    expect(byId('digest-write-btn')!.textContent).toContain('Write the digest');
    expect(call).not.toHaveBeenCalled();
  });

  it('shows the headline, the highlights, what to watch, the themes and where the words came from', async () => {
    const { byId, texts, call, write } = setup();
    await write();

    expect(call).toHaveBeenCalledWith(7);
    expect(byId('digest-headline-text')!.textContent).toContain('12 requests were raised');
    expect(byId('digest-label-text')!.textContent).toContain('Basic digest');
    expect(texts('digest-highlight-text')).toEqual([
      'Resolution got faster.',
      'Hardware was the busiest area.',
    ]);
    expect(texts('digest-watch-text')).toEqual(['2 open requests are past their deadline.']);
    expect(texts('digest-theme-text')).toEqual(['Slow first reply']);
    expect(byId('digest-generated-text')!.textContent).toContain('Last 7 days');
    expect(byId('digest-write-btn')!.textContent).toContain('Write it again');
  });

  it('leaves out the parts that are empty', async () => {
    const { byId, write } = setup(() => of(digest({ highlights: [], watch: [], themes: [] })));
    await write();

    expect(byId('digest-headline-text')).not.toBeNull();
    expect(byId('digest-highlights')).toBeNull();
    expect(byId('digest-watch')).toBeNull();
    expect(byId('digest-themes')).toBeNull();
  });

  it('keeps the numbers hidden until they are asked for, and hides them again', async () => {
    const { byId, texts, settle, write } = setup();
    await write();
    expect(byId('digest-numbers')).toBeNull();

    byId('digest-numbers-toggle-btn')!.click();
    await settle();

    expect(byId('digest-numbers-toggle-btn')!.getAttribute('aria-expanded')).toBe('true');
    expect(texts('digest-number-label-text')).toEqual([
      'Raised in the period',
      'Resolved in the period',
    ]);
    expect(texts('digest-number-value-text')).toEqual(['12, against 9 in the period before', '10']);

    byId('digest-numbers-toggle-btn')!.click();
    await settle();
    expect(byId('digest-numbers')).toBeNull();
  });

  it('asks for 30 days when that is chosen, and drops the digest of the other period', async () => {
    const { byId, call, settle, write } = setup((days) => of(digest({ days })));
    await write();
    expect(byId('digest-result')).not.toBeNull();

    byId('digest-days-30-btn')!.click();
    await settle();
    expect(byId('digest-result')).toBeNull();
    expect(byId('digest-days-30-btn')!.getAttribute('aria-pressed')).toBe('true');

    await write();
    expect(call).toHaveBeenLastCalledWith(30);
    expect(byId('digest-generated-text')!.textContent).toContain('Last 30 days');
  });

  it('cannot be asked twice while it is working, and the period cannot change meanwhile', async () => {
    const pending = new Subject<Digest>();
    const { byId, call, settle } = setup(() => pending);
    byId('digest-write-btn')!.click();
    await settle();

    expect(byId('digest-write-btn')!.hasAttribute('disabled')).toBe(true);
    expect(byId('digest-write-btn')!.textContent).toContain('Reading the numbers');
    expect(byId('digest-days-30-btn')!.hasAttribute('disabled')).toBe(true);
    byId('digest-write-btn')!.click();
    expect(call).toHaveBeenCalledTimes(1);

    pending.next(digest());
    pending.complete();
    await settle();
    expect(byId('digest-result')).not.toBeNull();
    expect(byId('digest-write-btn')!.hasAttribute('disabled')).toBe(false);
  });

  it.each([
    [429, 'many times'],
    [404, 'not available'],
    [500, 'could not be written'],
  ])('says so when the answer is %i, and can try again', async (status, text) => {
    let fail = true;
    const { byId, settle, write } = setup(() =>
      fail ? throwError(() => httpError(status)) : of(digest()),
    );
    await write();

    expect(byId('digest-error-text')!.textContent).toContain(text);
    expect(byId('digest-result')).toBeNull();

    fail = false;
    byId('digest-retry-btn')!.click();
    await settle();
    expect(byId('digest-error')).toBeNull();
    expect(byId('digest-result')).not.toBeNull();
  });
});
