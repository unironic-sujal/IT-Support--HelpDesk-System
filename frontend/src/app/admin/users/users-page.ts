import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { Subject, catchError, debounceTime, finalize, of, switchMap, tap } from 'rxjs';
import { toApiProblem } from '../../core/api/api-problem';
import { PagedResult } from '../../core/api/requests.models';
import {
  DEFAULT_USER_FILTERS,
  USER_ROLES,
  UserFilters,
  UserOption,
  UserRecord,
  UserRole,
  UserStatusFilter,
  UserSummary,
} from '../../core/api/users.models';
import { UsersService } from '../../core/api/users.service';
import { ManagementCounts } from '../../core/api/management-counts';
import { AuthService } from '../../core/auth/auth.service';
import { Notifier } from '../../core/ui/notifier';
import { badgeClasses } from '../../shared/ui/badge';
import { Icon } from '../../shared/ui/icon';
import { Pagination } from '../../shared/ui/pagination';
import { EmptyState, ErrorState, TableSkeleton } from '../../shared/ui/state-panels';
import { SystemHeader } from '../system-header';
import { UserFormDialog } from './user-form-dialog';
import { UserPasswordDialog } from './user-password-dialog';
import { sameUserFilters, userFiltersFromParams, userParamsFromFilters } from './users-query-params';

const SEARCH_DEBOUNCE_MS = 300;

type DialogState =
  | { kind: 'form'; user: UserRecord | null }
  | { kind: 'password'; user: UserRecord; mode: 'unlock' | 'password'; returnTo: UserRecord | null };

/**
 * User management (US-2.1 to US-2.3): create and edit people, their role and manager, deactivate, unlock and set a password. The role,
 * the status and the search are in the URL, so a link (such as the Admin assistant's "locked accounts") opens the list already narrowed.
 */
@Component({
  selector: 'app-users-page',
  imports: [EmptyState, ErrorState, Icon, Pagination, SystemHeader, TableSkeleton, UserFormDialog, UserPasswordDialog],
  templateUrl: './users-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UsersPage {
  private readonly usersService = inject(UsersService);
  private readonly auth = inject(AuthService);
  private readonly notifier = inject(Notifier);
  private readonly counts = inject(ManagementCounts);
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly load$ = new Subject<UserFilters>();
  private readonly search$ = new Subject<string>();

  protected readonly roles = USER_ROLES;
  protected readonly filters = signal<UserFilters>(userFiltersFromParams(this.route.snapshot.queryParamMap, DEFAULT_USER_FILTERS));
  protected readonly loading = signal(true);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly result = signal<PagedResult<UserRecord> | null>(null);
  protected readonly summary = signal<UserSummary | null>(null);
  protected readonly managers = signal<UserOption[]>([]);
  protected readonly dialog = signal<DialogState | null>(null);
  protected readonly currentUserId = computed(() => this.auth.user()?.id ?? 0);
  protected readonly filtered = computed(() => {
    const current = this.filters();
    return current.role !== '' || current.status !== '' || current.search.trim() !== '';
  });

  constructor() {
    this.load$
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.errorMessage.set(null);
        }),
        switchMap((filters) =>
          this.usersService.list(filters).pipe(
            tap((result) => this.result.set(result)),
            catchError((error: unknown) => {
              this.result.set(null);
              this.errorMessage.set(toApiProblem(error).detail ?? 'The users could not be loaded.');
              return of(null);
            }),
            finalize(() => this.loading.set(false)),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();

    this.search$
      .pipe(debounceTime(SEARCH_DEBOUNCE_MS), takeUntilDestroyed(this.destroyRef))
      .subscribe((search) => this.update({ search }));

    // A link to this page from the page itself (the assistant's, for one) changes the URL and not the page, so the filters follow the URL.
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const fromUrl = userFiltersFromParams(params, this.filters());
      if (!sameUserFilters(fromUrl, this.filters())) {
        this.filters.set(fromUrl);
        this.load$.next(fromUrl);
      }
    });

    this.refreshSide();
    this.load$.next(this.filters());
  }

  protected load(): void {
    this.load$.next(this.filters());
  }

  protected onSearch(event: Event): void {
    this.search$.next((event.target as HTMLInputElement).value);
  }

  protected setRole(event: Event): void {
    this.update({ role: (event.target as HTMLSelectElement).value as '' | UserRole });
  }

  protected setStatus(event: Event): void {
    this.update({ status: (event.target as HTMLSelectElement).value as UserStatusFilter });
  }

  protected clear(): void {
    this.apply({ ...DEFAULT_USER_FILTERS, pageSize: this.filters().pageSize });
  }

  protected setPage(page: number): void {
    this.apply({ ...this.filters(), page });
  }

  protected setPageSize(pageSize: number): void {
    this.apply({ ...this.filters(), pageSize, page: 1 });
  }

  protected openCreate(): void {
    this.dialog.set({ kind: 'form', user: null });
  }

  protected openEdit(user: UserRecord): void {
    this.dialog.set({ kind: 'form', user });
  }

  protected openUnlock(user: UserRecord): void {
    this.dialog.set({ kind: 'password', user, mode: 'unlock', returnTo: null });
  }

  /** From the edit dialog: set a password, then come back to the edit dialog with the fresh record. */
  protected openPassword(user: UserRecord): void {
    this.dialog.set({ kind: 'password', user, mode: 'password', returnTo: user });
  }

  protected closeDialog(): void {
    const current = this.dialog();
    this.dialog.set(current?.kind === 'password' && current.returnTo ? { kind: 'form', user: current.returnTo } : null);
  }

  protected onSaved(user: UserRecord, created: boolean): void {
    this.dialog.set(null);
    this.notifier.success(
      created
        ? `${user.fullName} was created.${user.role === 'Assignee' ? ' Link their sub-categories in Assignee Routing so they receive requests.' : ''}`
        : `${user.fullName} was saved.`,
    );
    this.afterChange();
  }

  protected onPasswordSaved(): void {
    this.dialog.set(null);
    this.afterChange();
  }

  protected roleBadge(role: UserRole): string {
    return badgeClasses(role === 'Admin' ? 'primary' : role === 'Assignee' ? 'info' : 'neutral');
  }

  protected statusText(user: UserRecord): string {
    if (!user.isActive) {
      return 'Inactive';
    }

    return user.isLocked ? `Locked (${user.failedAttempts}/${user.maxFailedAttempts} failed)` : 'Active';
  }

  protected statusClass(user: UserRecord): string {
    const base = 'inline-flex items-center rounded-full px-2.5 py-0.5 font-label text-label-md whitespace-nowrap';
    if (!user.isActive) {
      return `${base} bg-surface-container-high text-on-surface-variant`;
    }

    return `${base} ${user.isLocked ? 'bg-error-container text-on-error-container' : 'bg-success-container text-on-success-container'}`;
  }

  private update(patch: Partial<UserFilters>): void {
    this.apply({ ...this.filters(), page: 1, ...patch });
  }

  private apply(next: UserFilters): void {
    this.filters.set(next);
    void this.router.navigate([], { relativeTo: this.route, queryParams: userParamsFromFilters(next), replaceUrl: true });
    this.load$.next(next);
  }

  private afterChange(): void {
    this.refreshSide();
    this.load$.next(this.filters());
  }

  /** The counts and the manager choices change with every save. */
  private refreshSide(): void {
    this.usersService.summary().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: (value) => {
          this.summary.set(value);
          this.counts.userCount.set(value.total);
        },
        error: () => undefined });
    this.usersService.options().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: (value) => this.managers.set(value), error: () => undefined });
  }
}
