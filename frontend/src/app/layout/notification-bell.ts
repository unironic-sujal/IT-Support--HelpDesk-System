import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, HostListener, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink } from '@angular/router';
import { filter, finalize, interval } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { AppNotification, NOTIFICATION_PAGE_SIZE, NotificationTab, badgeText } from '../core/api/notifications.models';
import { NotificationsService } from '../core/api/notifications.service';
import { relativeTime } from '../core/format/relative-time';
import { Icon } from '../shared/ui/icon';

/** How often the badge asks the server while the tab is on screen. A page change asks too. */
export const NOTIFICATION_POLL_MS = 30_000;

/**
 * The bell in the top bar: a badge with the unread count and a panel with the latest lines, newest first. Opening a line
 * marks it read and goes to its request. The panel is a plain disclosure (button, then panel) so Tab, Escape and a click
 * outside all behave the way people expect.
 */
@Component({
  selector: 'app-notification-bell',
  imports: [Icon, RouterLink],
  template: `
    <div class="relative">
      <button
        type="button"
        class="relative flex h-10 w-10 items-center justify-center rounded-sm text-on-surface-variant transition-colors duration-state-change hover:bg-surface-container-low hover:text-on-surface focus-visible:outline-2 focus-visible:outline-primary"
        [class.bg-surface-variant]="open()"
        [attr.aria-label]="unread() > 0 ? 'Notifications, ' + unread() + ' unread' : 'Notifications'"
        [attr.aria-expanded]="open()"
        aria-controls="notifications-panel"
        (click)="toggle()"
        data-testid="notifications-bell-btn"
      >
        <app-icon name="notifications" [size]="22" />
        @if (unread() > 0) {
          <span
            class="absolute -right-0.5 -top-0.5 inline-flex min-w-5 items-center justify-center rounded-full bg-error px-1.5 font-label text-label-md tabular-nums text-on-error"
            data-testid="notifications-badge-text"
            >{{ badge() }}</span
          >
        }
      </button>
      <span class="sr-only" role="status" data-testid="notifications-announce-text">{{ announcement() }}</span>

      @if (open()) {
        <section
          id="notifications-panel"
          class="card absolute right-0 top-full z-30 mt-gutter-sm flex max-h-[min(36rem,80vh)] w-[24rem] max-w-[calc(100vw-1.5rem)] flex-col overflow-hidden"
          aria-label="Notifications"
          data-testid="notifications-panel"
        >
          <header class="flex items-center justify-between gap-gutter-md border-b border-outline-variant px-gutter-md py-gutter-sm">
            <div class="inline-flex rounded-md border border-outline-variant bg-surface-container-low p-0.5" role="group" aria-label="Show">
              <button type="button" class="rounded-sm px-gutter-md py-1 font-label text-label-md" [class]="tabClass('all')" [attr.aria-pressed]="tab() === 'all'" (click)="selectTab('all')" data-testid="notifications-tab-all-btn">All</button>
              <button type="button" class="rounded-sm px-gutter-md py-1 font-label text-label-md" [class]="tabClass('unread')" [attr.aria-pressed]="tab() === 'unread'" (click)="selectTab('unread')" data-testid="notifications-tab-unread-btn">Unread</button>
            </div>
            <button type="button" class="btn-ghost px-gutter-sm py-1" [disabled]="unread() === 0 || markingAll()" (click)="markAllRead()" data-testid="notifications-mark-all-btn">
              <app-icon name="check" [size]="16" />
              Mark all as read
            </button>
          </header>

          <div class="min-h-0 flex-1 overflow-y-auto" [attr.aria-busy]="loading()">
            @if (errorMessage(); as message) {
              <div class="flex flex-col items-start gap-gutter-sm p-gutter-lg" role="alert" data-testid="notifications-error">
                <p class="font-body text-body-md text-error">{{ message }}</p>
                <button type="button" class="btn-secondary" (click)="load()" data-testid="notifications-retry-btn">Try again</button>
              </div>
            } @else if (loading() && items().length === 0) {
              <div class="flex flex-col gap-gutter-md p-gutter-md" aria-hidden="true">
                @for (row of [1, 2, 3]; track row) {
                  <div class="h-12 animate-pulse rounded-sm bg-surface-container-high"></div>
                }
              </div>
            } @else if (items().length === 0) {
              <div class="flex flex-col items-center gap-gutter-sm px-gutter-lg py-gutter-xl text-center" data-testid="notifications-empty">
                <app-icon name="notifications" [size]="28" class="text-on-surface-variant" />
                <p class="font-title text-title-md text-on-surface">{{ tab() === 'unread' ? 'You are all caught up' : 'No notifications yet' }}</p>
                <p class="font-body text-body-md text-on-surface-variant">
                  {{ tab() === 'unread' ? 'Nothing is waiting to be read.' : 'You will see updates about your requests here.' }}
                </p>
              </div>
            } @else {
              <ul class="divide-y divide-outline-variant" data-testid="notifications-list">
                @for (item of items(); track item.id) {
                  <li>
                    <a
                      class="flex gap-gutter-md px-gutter-md py-gutter-md no-underline transition-colors duration-state-change hover:bg-surface-container-low focus-visible:bg-surface-container-low focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-primary"
                      [class.bg-surface-container-lowest]="item.isRead"
                      [routerLink]="item.requestId ? ['/requests', item.requestId] : null"
                      (click)="read(item)"
                      [attr.data-testid]="'notifications-item'"
                      [attr.data-unread]="!item.isRead"
                    >
                      <span class="mt-1.5 flex h-2 w-2 shrink-0 rounded-full" [class]="item.isRead ? 'bg-transparent' : 'bg-primary'" aria-hidden="true"></span>
                      <span class="flex min-w-0 flex-1 flex-col gap-0.5">
                        @if (!item.isRead) {
                          <span class="sr-only">Unread. </span>
                        }
                        <span class="font-label text-label-lg text-on-surface" data-testid="notifications-item-title-text">{{ item.title }}</span>
                        @if (item.reference) {
                          <span class="truncate font-body text-body-sm text-on-surface-variant" data-testid="notifications-item-request-text">
                            <span class="font-mono text-mono-sm">{{ item.reference }}</span>@if (item.requestTitle) { · {{ item.requestTitle }}}
                          </span>
                        }
                        @if (item.body) {
                          <span class="line-clamp-2 font-body text-body-sm text-on-surface-variant" data-testid="notifications-item-body-text">{{ item.body }}</span>
                        }
                        <time class="font-label text-label-md text-on-surface-variant" [attr.datetime]="item.createdAt" data-testid="notifications-item-time-text">{{ ago(item.createdAt) }}</time>
                      </span>
                    </a>
                  </li>
                }
              </ul>
              @if (hasMore()) {
                <div class="border-t border-outline-variant p-gutter-sm text-center">
                  <button type="button" class="btn-ghost" [disabled]="loading()" (click)="loadMore()" data-testid="notifications-more-btn">Show older</button>
                </div>
              }
            }
          </div>
        </section>
      }
    </div>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NotificationBell {
  private readonly api = inject(NotificationsService);
  private readonly router = inject(Router);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly unread = signal(0);
  protected readonly open = signal(false);
  protected readonly tab = signal<NotificationTab>('all');
  protected readonly items = signal<AppNotification[]>([]);
  protected readonly total = signal(0);
  protected readonly loading = signal(false);
  protected readonly markingAll = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  private readonly now = signal(Date.now());
  private page = 1;
  private requests = 0;
  /** Changes to the read state that the server has not confirmed yet. */
  private pendingWrites = 0;
  /** Goes up with every change, so a count that was asked for earlier can be told apart and dropped. */
  private countEpoch = 0;

  protected readonly badge = computed(() => badgeText(this.unread()));
  protected readonly hasMore = computed(() => this.items().length < this.total());
  /** Read out by screen readers when the number changes while nobody is looking at the bell. */
  protected readonly announcement = signal('');

  constructor() {
    this.refreshCount();
    interval(NOTIFICATION_POLL_MS)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.refreshCount());
    this.router.events
      .pipe(filter((event) => event instanceof NavigationEnd), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.refreshCount());
  }

  @HostListener('document:visibilitychange')
  protected onVisibility(): void {
    if (document.visibilityState === 'visible') {
      this.refreshCount();
    }
  }

  @HostListener('document:click', ['$event'])
  protected onDocumentClick(event: MouseEvent): void {
    if (this.open() && !this.host.nativeElement.contains(event.target as Node)) {
      this.open.set(false);
    }
  }

  @HostListener('keydown.escape')
  protected onEscape(): void {
    if (this.open()) {
      this.open.set(false);
      this.host.nativeElement.querySelector<HTMLElement>('[data-testid="notifications-bell-btn"]')?.focus();
    }
  }

  protected toggle(): void {
    if (this.open()) {
      this.open.set(false);
      return;
    }

    this.open.set(true);
    this.load();
  }

  protected selectTab(tab: NotificationTab): void {
    if (this.tab() !== tab) {
      this.tab.set(tab);
      this.load();
    }
  }

  protected tabClass(tab: NotificationTab): string {
    return this.tab() === tab ? 'bg-surface-container-lowest text-primary' : 'text-on-surface-variant hover:text-on-surface';
  }

  protected ago(iso: string): string {
    return relativeTime(iso, this.now());
  }

  /** Fetches the first page again (the panel was opened, the tab changed, or a retry). */
  protected load(): void {
    this.page = 1;
    this.fetch(false);
  }

  protected loadMore(): void {
    this.page += 1;
    this.fetch(true);
  }

  /** A line was opened: it is read, the badge goes down, and the link takes the person to the request. */
  protected read(item: AppNotification): void {
    this.open.set(false);
    if (item.isRead) {
      return;
    }

    this.items.update((list) => list.map((entry) => (entry.id === item.id ? { ...entry, isRead: true } : entry)));
    this.unread.update((count) => Math.max(0, count - 1));
    this.beginWrite();
    this.api
      .markRead(item.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        complete: () => this.endWrite(),
        error: () => this.endWrite(),
      });
  }

  protected markAllRead(): void {
    this.markingAll.set(true);
    this.beginWrite();
    this.api
      .markAllRead()
      .pipe(
        finalize(() => this.markingAll.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: () => {
          this.unread.set(0);
          if (this.tab() === 'unread') {
            this.items.set([]);
            this.total.set(0);
          } else {
            this.items.update((list) => list.map((entry) => ({ ...entry, isRead: true })));
          }
          this.endWrite();
        },
        error: (error: unknown) => {
          this.errorMessage.set(toApiProblem(error).detail ?? 'The notifications could not be updated.');
          this.endWrite();
        },
      });
  }

  private fetch(append: boolean): void {
    const request = ++this.requests;
    this.loading.set(true);
    this.errorMessage.set(null);
    this.now.set(Date.now());
    this.api
      .list(this.page, NOTIFICATION_PAGE_SIZE, this.tab() === 'unread')
      .pipe(
        finalize(() => {
          if (request === this.requests) {
            this.loading.set(false);
          }
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (result) => {
          if (request !== this.requests) {
            return;
          }

          this.items.update((list) => (append ? [...list, ...result.items.filter((item) => !list.some((entry) => entry.id === item.id))] : result.items));
          this.total.set(result.totalCount);
        },
        error: (error: unknown) => {
          if (request === this.requests) {
            this.errorMessage.set(toApiProblem(error).detail ?? 'The notifications could not be loaded.');
          }
        },
      });
  }

  /**
   * The badge is lowered at once, before the server has been told. Opening the line also changes the page, which asks for the
   * count again; that question can reach the server before the "read" does and bring the old number back. So while a change is
   * unconfirmed no count is asked for, and one that was already on its way is dropped.
   */
  private beginWrite(): void {
    this.pendingWrites++;
    this.countEpoch++;
  }

  /** The server has the change (or refused it): the count it gives from here on is the true one. */
  private endWrite(): void {
    this.pendingWrites = Math.max(0, this.pendingWrites - 1);
    this.refreshCount();
  }

  /** Asks for the badge number. A failure keeps the number that is showing: the next try is 30 seconds away. */
  private refreshCount(): void {
    if (document.visibilityState === 'hidden' || this.pendingWrites > 0) {
      return;
    }

    const epoch = this.countEpoch;
    this.api
      .unreadCount()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (count) => {
          if (epoch !== this.countEpoch || this.pendingWrites > 0) {
            return;
          }

          const before = this.unread();
          this.unread.set(count);
          if (count > before && !this.open()) {
            this.announcement.set(`You have ${count} unread ${count === 1 ? 'notification' : 'notifications'}.`);
          }
        },
        error: () => undefined,
      });
  }
}
