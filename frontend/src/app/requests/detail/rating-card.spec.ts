import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Subject, of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { RequestDetail } from '../../core/api/requests.models';
import { RequestsService } from '../../core/api/requests.service';
import { RatingCard } from './rating-card';

const resolved: RequestDetail = {
  id: 12,
  reference: 'IT-000012',
  title: 'Docking station is not detected',
  description: 'The dock stopped working.',
  category: 'Hardware',
  subCategory: 'Hardware',
  priority: 'Medium',
  status: 'Resolved',
  holdReason: null,
  requesterName: 'Ravi Requester',
  assigneeName: 'Sam Assignee',
  assetTag: null,
  deviceType: null,
  targetSystem: null,
  vpnStartDate: null,
  vpnDurationMonths: null,
  vpnReason: null,
  vpnExpiryDate: null,
  approval: null,
  slaTargetMinutes: 1440,
  createdAt: '2026-12-08T14:30:00Z',
  updatedAt: '2026-12-08T16:30:00Z',
  resolvedAt: '2026-12-08T16:30:00Z',
  minimumPriority: 'Low',
  reopenCount: 0,
  requesterReplied: false,
  reassignAsk: null,
  sla: { state: 'Met', dueAt: null, targetMinutes: 1440, usedMinutes: 120, remainingMinutes: 1320 },
  actions: ['Reopen', 'Rate', 'Comment'],
  priorityOptions: [],
  assigneeOptions: [],
  rating: null,
  rowVersion: 'AAAAAAAAB9E=',
};

const rated: RequestDetail = {
  ...resolved,
  rating: { score: 4, comment: 'Quick and polite.', ratedAt: '2026-12-08T17:00:00Z' },
};

function setup(request: RequestDetail, rate = vi.fn()) {
  TestBed.configureTestingModule({ providers: [{ provide: RequestsService, useValue: { rate } }] });
  const fixture: ComponentFixture<RatingCard> = TestBed.createComponent(RatingCard);
  fixture.componentRef.setInput('request', request);
  const done = vi.fn();
  const stale = vi.fn();
  fixture.componentInstance.done.subscribe(done);
  fixture.componentInstance.stale.subscribe(stale);
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  const byId = (id: string) => element.querySelector<HTMLElement>(`[data-testid="${id}"]`);
  const stars = () =>
    Array.from(element.querySelectorAll<HTMLInputElement>('[data-testid="rating-star-radio"]'));
  const choose = (score: number) => {
    stars()[score - 1].click();
    fixture.detectChanges();
  };
  const type = (text: string) => {
    const box = byId('rating-comment-input') as HTMLTextAreaElement;
    box.value = text;
    box.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  };
  const submit = () => {
    byId('rating-submit-btn')!.click();
    fixture.detectChanges();
  };
  return { fixture, element, byId, stars, choose, type, submit, done, stale, rate };
}

describe('RatingCard', () => {
  it('asks the Requester of a resolved request for 1 to 5 stars, with a name for each star', () => {
    const { stars, byId } = setup(resolved);

    expect(stars().map((star) => star.getAttribute('aria-label'))).toEqual([
      '1 star',
      '2 stars',
      '3 stars',
      '4 stars',
      '5 stars',
    ]);
    expect(byId('rating-submit-btn')!.textContent).toContain('Send rating');
    expect(byId('rating-cancel-btn')).toBeNull();
  });

  it('refuses to send without a star and says so', () => {
    const { byId, submit, rate } = setup(resolved);

    submit();

    expect(rate).not.toHaveBeenCalled();
    expect(byId('rating-score-error-text')!.textContent).toContain(
      'Choose a rating from 1 to 5 stars.',
    );
  });

  it('sends the stars and the trimmed comment, and hands the updated request on', () => {
    const rate = vi.fn().mockReturnValue(of(rated));
    const { choose, type, submit, done, byId } = setup(resolved, rate);

    choose(4);
    expect(byId('rating-word-text')!.textContent).toBe('Happy');
    type('  Quick and polite.  ');
    submit();

    expect(rate).toHaveBeenCalledWith(12, 4, 'Quick and polite.');
    expect(done).toHaveBeenCalledWith(rated);
  });

  it('sends no comment at all when it was left blank', () => {
    const rate = vi.fn().mockReturnValue(of(rated));
    const { choose, type, submit } = setup(resolved, rate);

    choose(5);
    type('   ');
    submit();

    expect(rate).toHaveBeenCalledWith(12, 5, null);
  });

  it('cannot be sent twice while the first answer is on its way', () => {
    const pending = new Subject<RequestDetail>();
    const rate = vi.fn().mockReturnValue(pending);
    const { choose, submit, byId } = setup(resolved, rate);

    choose(3);
    submit();
    submit();

    expect(rate).toHaveBeenCalledTimes(1);
    expect((byId('rating-submit-btn') as HTMLButtonElement).disabled).toBe(true);
  });

  it('shows what the server refused and keeps what was typed', () => {
    const rate = vi
      .fn()
      .mockReturnValue(
        throwError(
          () =>
            new HttpErrorResponse({
              status: 409,
              error: {
                status: 409,
                detail: 'You can rate a request once support has resolved it.',
              },
            }),
        ),
      );
    const { choose, type, submit, byId, stale } = setup(resolved, rate);

    choose(2);
    type('Slow.');
    submit();

    expect(byId('rating-error-text')!.textContent).toContain(
      'You can rate a request once support has resolved it.',
    );
    expect((byId('rating-comment-input') as HTMLTextAreaElement).value).toBe('Slow.');
    expect(stale).toHaveBeenCalled();
  });

  it('shows the answer once rated, with a way to change it for the Requester', () => {
    const { byId, fixture, element } = setup(rated);

    expect(byId('rating-summary-text')!.textContent).toContain('4 of 5 · Happy');
    expect(byId('rating-comment-text')!.textContent).toBe('Quick and polite.');
    expect(element.querySelector('[role="img"]')!.getAttribute('aria-label')).toBe(
      '4 out of 5 stars',
    );
    expect(element.textContent).toContain('Your rating');

    byId('rating-change-btn')!.click();
    fixture.detectChanges();

    expect(byId('rating-submit-btn')!.textContent).toContain('Update rating');
    expect((byId('rating-comment-input') as HTMLTextAreaElement).value).toBe('Quick and polite.');
    expect(
      (element.querySelectorAll('[data-testid="rating-star-radio"]')[3] as HTMLInputElement)
        .checked,
    ).toBe(true);

    byId('rating-cancel-btn')!.click();
    fixture.detectChanges();
    expect(byId('rating-summary-text')).not.toBeNull();
  });

  it('shows support the answer without a way to change it', () => {
    const { byId, element } = setup({ ...rated, actions: ['Comment'] });

    expect(element.textContent).toContain('Requester rating');
    expect(byId('rating-summary-text')!.textContent).toContain('4 of 5');
    expect(byId('rating-change-btn')).toBeNull();
    expect(element.querySelector('form')).toBeNull();
  });

  it('shows nothing to someone who cannot rate when nobody has', () => {
    const { element } = setup({ ...resolved, actions: ['Comment'] });

    expect(element.querySelector('[data-testid="rating-card"]')).toBeNull();
  });
});
