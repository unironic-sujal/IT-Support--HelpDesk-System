import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Subject, catchError, finalize, of, switchMap, tap } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { CatalogService } from '../core/api/catalog.service';
import {
  MyRequestsSummary,
  PagedResult,
  RequestListFilters,
  RequestListItem,
  RequestSortField,
  SubCategory,
  SubCategoryFilterOption,
} from '../core/api/requests.models';
import { RequestsService } from '../core/api/requests.service';
import { PriorityBadge } from '../shared/badges/priority-badge';
import { StatusBadge } from '../shared/badges/status-badge';
import { Icon } from '../shared/ui/icon';
import { IconName } from '../shared/ui/icon-names';
import { PageHeader } from '../shared/ui/page-header';
import { Pagination } from '../shared/ui/pagination';
import { EmptyState, ErrorState, TableSkeleton } from '../shared/ui/state-panels';
import { StatCard } from '../shared/ui/stat-card';
import { filtersFromParams, hasActiveFilters, paramsFromFilters } from './list-query-params';
import { RequestFilterBar } from './request-filter-bar';

interface Launcher {
  id: number;
  title: string;
  hint: string;
  icon: IconName;
  tone: string;
}

/** The sub-categories shown as quick starts, with the wording of the design. */
const LAUNCHERS: Record<string, { title: string; icon: IconName; tone: string }> = {
  Hardware: { title: 'Hardware', icon: 'laptop_mac', tone: 'bg-surface-variant text-primary' },
  'VPN Access': { title: 'VPN Access', icon: 'vpn_lock', tone: 'bg-surface-variant text-primary' },
  'Server / Network Outage': { title: 'Network Outage', icon: 'warning', tone: 'bg-error-container text-on-error-container' },
  'Account & Access': { title: 'Account & Access', icon: 'passkey', tone: 'bg-warning-container text-on-warning-container' },
};

/** What is special about a sub-category, read from its rules so the wording cannot drift from them. */
function launcherHint(item: SubCategory): string {
  if (item.requiresVpnDetails || item.requiresApproval) {
    return 'Manager approval';
  }
  if (item.defaultPriority === 'High' || item.defaultPriority === 'Critical') {
    return `Auto ${item.defaultPriority} priority`;
  }
  if (item.assetTagRule === 'Required') {
    return 'Asset tag required';
  }

  return 'Quick start';
}

const FIRST_DIRECTION: Record<RequestSortField, boolean> = {
  Created: true,
  Reference: true,
  Priority: false,
  Status: false,
  Urgency: false,
};

@Component({
  selector: 'app-my-requests-page',
  imports: [
    DatePipe,
    EmptyState,
    ErrorState,
    Icon,
    PageHeader,
    Pagination,
    PriorityBadge,
    RequestFilterBar,
    RouterLink,
    StatCard,
    StatusBadge,
    TableSkeleton,
  ],
  templateUrl: './my-requests-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MyRequestsPage {
  private readonly requestsService = inject(RequestsService);
  private readonly catalog = inject(CatalogService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly load$ = new Subject<RequestListFilters>();

  protected readonly filters = signal<RequestListFilters>(filtersFromParams(this.route.snapshot.queryParamMap));
  protected readonly loading = signal(true);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly result = signal<PagedResult<RequestListItem> | null>(null);
  protected readonly summary = signal<MyRequestsSummary | null>(null);
  protected readonly subCategories = signal<SubCategory[]>([]);
  protected readonly filterOptions = signal<SubCategoryFilterOption[]>([]);
  protected readonly filtered = computed(() => hasActiveFilters(this.filters()));
  protected readonly launchers = computed<Launcher[]>(() =>
    this.subCategories()
      .filter((item) => LAUNCHERS[item.name])
      .map((item) => ({ id: item.id, hint: launcherHint(item), ...LAUNCHERS[item.name] })),
  );

  constructor() {
    this.load$
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.errorMessage.set(null);
        }),
        switchMap((filters) =>
          this.requestsService.getMine(filters).pipe(
            tap((result) => this.result.set(result)),
            catchError((error: unknown) => {
              this.result.set(null);
              this.errorMessage.set(toApiProblem(error).detail ?? 'Your requests could not be loaded.');
              return of(null);
            }),
            finalize(() => this.loading.set(false)),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();

    this.catalog
      .getSubCategories()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ next: (items) => this.subCategories.set(items), error: () => undefined });
    this.catalog
      .getSubCategoryFilterOptions()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ next: (items) => this.filterOptions.set(items), error: () => undefined });
    this.requestsService
      .getMineSummary()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ next: (summary) => this.summary.set(summary), error: () => undefined });

    this.load$.next(this.filters());
  }

  protected load(): void {
    this.load$.next(this.filters());
  }

  /** A filter or sort change goes back to page 1. */
  protected update(patch: Partial<RequestListFilters>): void {
    this.apply({ ...this.filters(), page: 1, ...patch });
  }

  protected clear(): void {
    const current = this.filters();
    this.apply({ ...current, page: 1, status: '', priority: '', subCategoryId: null, search: '', createdFrom: '', createdTo: '' });
  }

  protected setPage(page: number): void {
    this.apply({ ...this.filters(), page });
  }

  protected setPageSize(pageSize: number): void {
    this.apply({ ...this.filters(), pageSize, page: 1 });
  }

  protected sortBy(field: RequestSortField): void {
    const current = this.filters();
    const descending = current.sort === field ? !current.descending : FIRST_DIRECTION[field];
    this.update({ sort: field, descending });
  }

  protected ariaSort(field: RequestSortField): 'ascending' | 'descending' | 'none' {
    const current = this.filters();
    if (current.sort !== field) {
      return 'none';
    }

    return current.descending ? 'descending' : 'ascending';
  }

  protected sortIcon(field: RequestSortField): IconName {
    const state = this.ariaSort(field);
    return state === 'none' ? 'unfold_more' : state === 'descending' ? 'arrow_downward' : 'arrow_upward';
  }

  private apply(next: RequestListFilters): void {
    this.filters.set(next);
    void this.router.navigate([], { relativeTo: this.route, queryParams: paramsFromFilters(next), replaceUrl: true });
    this.load$.next(next);
  }
}
