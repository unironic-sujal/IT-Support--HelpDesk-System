import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Subject, catchError, finalize, of, switchMap, tap } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { CatalogService } from '../core/api/catalog.service';
import {
  MyRequestsSummary,
  PagedResult,
  MyRequestsFilters,
  RequestListItem,
  RequestSortField,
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
import { hasActiveMyFilters, myFiltersFromParams, myParamsFromFilters } from './my-query-params';
import { RequestFilterBar } from './request-filter-bar';

type MyView = 'All' | 'Open' | 'New' | 'InProgress' | 'Waiting' | 'Resolved';

/** The quick views above the list. Each one is a choice of the status filter, or of the "not resolved" filter. */
const VIEWS: {
  view: MyView;
  label: string;
  testId: string;
  count: (summary: MyRequestsSummary) => number;
}[] = [
  { view: 'All', label: 'All', testId: 'my-requests-view-all-btn', count: (s) => s.total },
  { view: 'Open', label: 'Open', testId: 'my-requests-view-open-btn', count: (s) => s.active },
  { view: 'New', label: 'New', testId: 'my-requests-view-new-btn', count: (s) => s.new },
  {
    view: 'InProgress',
    label: 'In progress',
    testId: 'my-requests-view-in-progress-btn',
    count: (s) => s.inProgress,
  },
  {
    view: 'Waiting',
    label: 'Waiting',
    testId: 'my-requests-view-waiting-btn',
    count: (s) => s.waitingForResponse,
  },
  {
    view: 'Resolved',
    label: 'Resolved',
    testId: 'my-requests-view-resolved-btn',
    count: (s) => s.resolved,
  },
];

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
  private readonly load$ = new Subject<MyRequestsFilters>();

  protected readonly filters = signal<MyRequestsFilters>(
    myFiltersFromParams(this.route.snapshot.queryParamMap),
  );
  protected readonly loading = signal(true);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly result = signal<PagedResult<RequestListItem> | null>(null);
  protected readonly summary = signal<MyRequestsSummary | null>(null);
  protected readonly filterOptions = signal<SubCategoryFilterOption[]>([]);
  protected readonly filtered = computed(() => hasActiveMyFilters(this.filters()));
  protected readonly views = VIEWS;
  /** The view that matches the filters now. None while the reply filter is on: that one has its own strip. */
  protected readonly currentView = computed<MyView | null>(() => {
    const { needsReply, open, status } = this.filters();
    if (needsReply) {
      return null;
    }

    switch (status) {
      case 'New':
        return 'New';
      case 'InProgress':
        return 'InProgress';
      case 'BlockedWaitingForApproval':
        return 'Waiting';
      case 'Resolved':
        return 'Resolved';
      default:
        return open ? 'Open' : 'All';
    }
  });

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
              this.errorMessage.set(
                toApiProblem(error).detail ?? 'Your requests could not be loaded.',
              );
              return of(null);
            }),
            finalize(() => this.loading.set(false)),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();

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
  protected update(patch: Partial<MyRequestsFilters>): void {
    // A status chosen in the list filter replaces the "open" view: the two cannot both apply.
    this.apply({ ...this.filters(), page: 1, ...(patch.status ? { open: false } : {}), ...patch });
  }

  protected selectView(view: MyView): void {
    const none = { open: false, needsReply: false, status: '' as const };
    switch (view) {
      case 'Open':
        this.update({ ...none, open: true });
        break;
      case 'New':
        this.update({ ...none, status: 'New' });
        break;
      case 'InProgress':
        this.update({ ...none, status: 'InProgress' });
        break;
      case 'Waiting':
        this.update({ ...none, status: 'BlockedWaitingForApproval' });
        break;
      case 'Resolved':
        this.update({ ...none, status: 'Resolved' });
        break;
      default:
        this.update(none);
    }
  }

  protected clear(): void {
    const current = this.filters();
    this.apply({
      ...current,
      page: 1,
      status: '',
      priority: '',
      subCategoryId: null,
      search: '',
      createdFrom: '',
      createdTo: '',
      open: false,
      needsReply: false,
    });
  }

  /** Shows only the requests that wait for this person's answer, or all of them again. */
  protected showNeedsReply(only: boolean): void {
    this.update(only ? { needsReply: true, open: false, status: '' } : { needsReply: false });
  }

  /** Support is waiting for this person's answer: the row says so, so it is not missed among the others. */
  protected needsReply(row: RequestListItem): boolean {
    return row.status === 'BlockedWaitingForApproval' && row.holdReason === 'Information';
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
    return state === 'none'
      ? 'unfold_more'
      : state === 'descending'
        ? 'arrow_downward'
        : 'arrow_upward';
  }

  private apply(next: MyRequestsFilters): void {
    this.filters.set(next);
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: myParamsFromFilters(next),
      replaceUrl: true,
    });
    this.load$.next(next);
  }
}
