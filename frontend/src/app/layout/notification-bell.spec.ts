import { HttpErrorResponse } from '@angular/common/http';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { Subject, of, throwError } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { AppNotification } from '../core/api/notifications.models';
import { NotificationsService } from '../core/api/notifications.service';
import { PagedResult } from '../core/api/requests.models';
import { NOTIFICATION_POLL_MS, NotificationBell } from './notification-bell';

@Component({ template: '' })
class BlankPage {}

const line = (over: Partial<AppNotification>): AppNotification => ({
  id: 1,
  type: 'Assigned',
  title: 'A request was assigned to you',
  body: 'Ravi Requester raised a Medium priority request in Hardware.',
  requestId: 7,
  reference: 'HD-2026-0007',
  requestTitle: 'Laptop will not boot',
  createdAt: new Date(Date.now() - 5 * 60_000).toISOString(),
  isRead: false,
  ...over,
});

const page = (items: AppNotification[], totalCount = items.length): PagedResult<AppNotification> => ({ items, page: 1, pageSize: 20, totalCount });

function setup(overrides: Partial<Record<keyof NotificationsService, unknown>> = {}, items: AppNotification[] = [line({ id: 2 }), line({ id: 1, isRead: true, title: 'Your request was resolved' })]) {
  const base = {
    unreadCount: vi.fn(() => of(1)),
    list: vi.fn((_page: number, _size: number, unreadOnly: boolean) => of(page(unreadOnly ? items.filter((item) => !item.isRead) : items))),
    markRead: vi.fn(() => of(undefined)),
    markAllRead: vi.fn(() => of(1)),
  };
  const service = { ...base, ...overrides } as typeof base;
  TestBed.configureTestingModule({ imports: [NotificationBell], providers: [provideRouter([{ path: 'requests/:id', component: BlankPage }]), { provide: NotificationsService, useValue: service }] });

  const fixture = TestBed.createComponent(NotificationBell);
  fixture.detectChanges();
  return { fixture, element: fixture.nativeElement as HTMLElement, service };
}

const find = (root: ParentNode, id: string) => root.querySelector<HTMLElement>(`[data-testid="${id}"]`);
const all = (root: ParentNode, id: string) => Array.from(root.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`));
const text = (root: ParentNode, id: string) => find(root, id)?.textContent?.replace(/\s+/g, ' ').trim();

async function settle(fixture: { detectChanges(): void; whenStable(): Promise<unknown> }) {
  await fixture.whenStable();
  fixture.detectChanges();
}

async function openPanel(fixture: { detectChanges(): void; whenStable(): Promise<unknown> }, element: HTMLElement) {
  find(element, 'notifications-bell-btn')!.click();
  await settle(fixture);
}

describe('NotificationBell', () => {
  afterEach(() => vi.useRealTimers());

  it('shows the unread count on the badge and in the button name', async () => {
    const { fixture, element } = setup({ unreadCount: vi.fn(() => of(3)) });
    await settle(fixture);

    expect(text(element, 'notifications-badge-text')).toBe('3');
    expect(find(element, 'notifications-bell-btn')?.getAttribute('aria-label')).toBe('Notifications, 3 unread');
    expect(find(element, 'notifications-panel')).toBeNull();
  });

  it('shows no badge when nothing is unread, and says "99+" for a lot', async () => {
    const none = setup({ unreadCount: vi.fn(() => of(0)) });
    await settle(none.fixture);
    expect(find(none.element, 'notifications-badge-text')).toBeNull();
    expect(find(none.element, 'notifications-bell-btn')?.getAttribute('aria-label')).toBe('Notifications');

    TestBed.resetTestingModule();
    const many = setup({ unreadCount: vi.fn(() => of(250)) });
    await settle(many.fixture);
    expect(text(many.element, 'notifications-badge-text')).toBe('99+');
  });

  it('asks again every 30 seconds and when the page changes, and announces a rise', async () => {
    vi.useFakeTimers();
    const counts = [1, 1, 4];
    const unreadCount = vi.fn(() => of(counts.shift() ?? 4));
    const { fixture, element } = setup({ unreadCount });
    await vi.advanceTimersByTimeAsync(0);
    expect(unreadCount).toHaveBeenCalledTimes(1);

    await vi.advanceTimersByTimeAsync(NOTIFICATION_POLL_MS);
    expect(unreadCount).toHaveBeenCalledTimes(2);

    await TestBed.inject(Router).navigateByUrl('/');
    fixture.detectChanges();
    expect(unreadCount).toHaveBeenCalledTimes(3);
    expect(text(element, 'notifications-badge-text')).toBe('4');
    expect(text(element, 'notifications-announce-text')).toBe('You have 4 unread notifications.');
  });

  it('keeps the number it has when asking fails', async () => {
    vi.useFakeTimers();
    const unreadCount = vi.fn().mockReturnValueOnce(of(2)).mockReturnValue(throwError(() => new HttpErrorResponse({ status: 500 })));
    const { fixture, element } = setup({ unreadCount });
    await vi.advanceTimersByTimeAsync(NOTIFICATION_POLL_MS);
    fixture.detectChanges();

    expect(text(element, 'notifications-badge-text')).toBe('2');
  });

  it('opens a panel with the latest lines, unread ones marked, and closes it on a second click', async () => {
    const { fixture, element, service } = setup();
    await openPanel(fixture, element);

    expect(service.list).toHaveBeenCalledWith(1, 20, false);
    expect(find(element, 'notifications-bell-btn')?.getAttribute('aria-expanded')).toBe('true');
    const rows = all(element, 'notifications-item');
    expect(rows).toHaveLength(2);
    expect(rows[0].getAttribute('data-unread')).toBe('true');
    expect(rows[1].getAttribute('data-unread')).toBe('false');
    expect(text(rows[0], 'notifications-item-title-text')).toBe('A request was assigned to you');
    expect(text(rows[0], 'notifications-item-request-text')).toBe('HD-2026-0007 · Laptop will not boot');
    expect(text(rows[0], 'notifications-item-time-text')).toBe('5 min ago');
    expect(rows[0].getAttribute('href')).toBe('/requests/7');

    find(element, 'notifications-bell-btn')!.click();
    fixture.detectChanges();
    expect(find(element, 'notifications-panel')).toBeNull();
  });

  it('marks a line read when it is opened, lowers the badge and closes the panel', async () => {
    const { fixture, element, service } = setup({ unreadCount: vi.fn().mockReturnValueOnce(of(1)).mockReturnValue(of(0)) });
    await settle(fixture);
    await openPanel(fixture, element);

    all(element, 'notifications-item')[0].click();
    fixture.detectChanges();

    expect(service.markRead).toHaveBeenCalledWith(2);
    expect(find(element, 'notifications-badge-text')).toBeNull();
    expect(find(element, 'notifications-panel')).toBeNull();
  });

  it('does not tell the server again about a line that was already read', async () => {
    const { fixture, element, service } = setup();
    await openPanel(fixture, element);

    all(element, 'notifications-item')[1].click();

    expect(service.markRead).not.toHaveBeenCalled();
  });

  it('does not let a count that was already on its way bring the old number back', async () => {
    const stale = new Subject<number>();
    const unreadCount = vi.fn().mockReturnValueOnce(of(2)).mockReturnValueOnce(stale).mockReturnValue(of(1));
    const { fixture, element } = setup({ unreadCount, markRead: vi.fn(() => of(undefined)) });
    await settle(fixture);
    await TestBed.inject(Router).navigateByUrl('/requests/3');
    await openPanel(fixture, element);
    expect(unreadCount).toHaveBeenCalledTimes(2);

    all(element, 'notifications-item')[0].click();
    fixture.detectChanges();
    stale.next(2);
    stale.complete();
    await settle(fixture);

    expect(text(element, 'notifications-badge-text')).toBe('1');
  });

  it('waits for the server to have the line as read before it asks for the count, so opening a request keeps the lower number', async () => {
    const saved = new Subject<void>();
    const unreadCount = vi.fn().mockReturnValueOnce(of(2)).mockReturnValue(of(1));
    const { fixture, element } = setup({ unreadCount, markRead: vi.fn(() => saved) });
    await settle(fixture);
    await openPanel(fixture, element);

    all(element, 'notifications-item')[0].click();
    await TestBed.inject(Router).navigateByUrl('/requests/7');
    await settle(fixture);

    expect(unreadCount).toHaveBeenCalledTimes(1);
    expect(text(element, 'notifications-badge-text')).toBe('1');

    saved.next();
    saved.complete();
    await settle(fixture);

    expect(unreadCount).toHaveBeenCalledTimes(2);
    expect(text(element, 'notifications-badge-text')).toBe('1');
  });

  it('marks everything read in one go', async () => {
    const unreadCount = vi.fn().mockReturnValueOnce(of(2)).mockReturnValue(of(0));
    const { fixture, element, service } = setup({ unreadCount });
    await settle(fixture);
    await openPanel(fixture, element);

    find(element, 'notifications-mark-all-btn')!.click();
    await settle(fixture);

    expect(service.markAllRead).toHaveBeenCalledTimes(1);
    expect(find(element, 'notifications-badge-text')).toBeNull();
    expect(all(element, 'notifications-item').every((row) => row.getAttribute('data-unread') === 'false')).toBe(true);
    expect((find(element, 'notifications-mark-all-btn') as HTMLButtonElement).disabled).toBe(true);
  });

  it('shows only the unread lines on the Unread tab, and a friendly message when there are none', async () => {
    const { fixture, element, service } = setup({}, [line({ id: 1, isRead: true })]);
    await openPanel(fixture, element);
    expect(all(element, 'notifications-item')).toHaveLength(1);

    find(element, 'notifications-tab-unread-btn')!.click();
    await settle(fixture);

    expect(service.list).toHaveBeenLastCalledWith(1, 20, true);
    expect(text(element, 'notifications-empty')).toContain('You are all caught up');
    expect(find(element, 'notifications-tab-unread-btn')?.getAttribute('aria-pressed')).toBe('true');
  });

  it('says so when there is nothing at all', async () => {
    const { fixture, element } = setup({}, []);
    await openPanel(fixture, element);

    expect(text(element, 'notifications-empty')).toContain('No notifications yet');
  });

  it('loads older lines below the ones it has, without repeating any', async () => {
    const first = Array.from({ length: 20 }, (_, index) => line({ id: 100 - index, isRead: true }));
    const second = [line({ id: 80, isRead: true }), line({ id: 79, isRead: true })];
    const list = vi.fn((pageNumber: number) => of({ items: pageNumber === 1 ? first : [first[19], ...second], page: pageNumber, pageSize: 20, totalCount: 22 }));
    const { fixture, element } = setup({ list });
    await openPanel(fixture, element);
    expect(all(element, 'notifications-item')).toHaveLength(20);

    find(element, 'notifications-more-btn')!.click();
    await settle(fixture);

    expect(list).toHaveBeenLastCalledWith(2, 20, false);
    expect(all(element, 'notifications-item')).toHaveLength(22);
    expect(find(element, 'notifications-more-btn')).toBeNull();
  });

  it('shows the reason when the list cannot be loaded, and loads again on request', async () => {
    const failure = new HttpErrorResponse({ status: 500, error: { status: 500, detail: 'The database is busy.' } });
    const list = vi.fn().mockReturnValueOnce(throwError(() => failure)).mockReturnValue(of(page([line({ id: 5 })])));
    const { fixture, element } = setup({ list });
    await openPanel(fixture, element);

    expect(text(element, 'notifications-error')).toContain('The database is busy.');

    find(element, 'notifications-retry-btn')!.click();
    await settle(fixture);

    expect(all(element, 'notifications-item')).toHaveLength(1);
    expect(find(element, 'notifications-error')).toBeNull();
  });

  it('closes on Escape and gives the focus back to the bell, and closes on a click elsewhere', async () => {
    const { fixture, element } = setup();
    document.body.append(element);
    try {
      await openPanel(fixture, element);
      find(element, 'notifications-tab-all-btn')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
      fixture.detectChanges();
      expect(find(element, 'notifications-panel')).toBeNull();
      expect(document.activeElement).toBe(find(element, 'notifications-bell-btn'));

      await openPanel(fixture, element);
      document.body.click();
      fixture.detectChanges();
      expect(find(element, 'notifications-panel')).toBeNull();
    } finally {
      element.remove();
    }
  });

  it('keeps the panel open on a click inside it', async () => {
    const { fixture, element } = setup();
    document.body.append(element);
    try {
      await openPanel(fixture, element);
      find(element, 'notifications-panel')!.click();
      fixture.detectChanges();

      expect(find(element, 'notifications-panel')).not.toBeNull();
    } finally {
      element.remove();
    }
  });
});
