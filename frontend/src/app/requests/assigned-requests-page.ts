import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Subject, catchError, finalize, of, switchMap, tap } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { CatalogService } from '../core/api/catalog.service';
import {
  AssignedRequestItem,
  AssignedRequestsFilters,
  AssignedSummary,
  PagedResult,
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
import { SlaText } from '../shared/ui/sla-text';
import { EmptyState, ErrorState, TableSkeleton } from '../shared/ui/state-panels';
import { StatCard } from '../shared/ui/stat-card';
import { assignedFiltersFromParams, assignedParamsFromFilters, hasActiveAssignedFilters } from './assigned-query-params';
import { AvailabilityNote } from './availability-note';
import { RequestFilterBar } from './request-filter-bar';

type QueueTab = 'All' | 'Open' | 'New' | 'InProgress' | 'Waiting' | 'AtRisk' | 'Overdue' | 'Resolved';

/** The quick views above the queue. Each one is a choice of the view or of the status filter. */
const TABS: {
  tab: QueueTab;
  label: string;
  testId: string;
  filters: Pick<AssignedRequestsFilters, 'view' | 'status'>;
  count: (summary: AssignedSummary) => number;
}[] = [
  { tab: 'All', label: 'All', testId: 'assigned-requests-view-all-btn', filters: { view: 'All', status: '' }, count: (s) => s.total },
  { tab: 'Open', label: 'Open', testId: 'assigned-requests-view-open-btn', filters: { view: 'Open', status: '' }, count: (s) => s.open },
  { tab: 'New', label: 'New', testId: 'assigned-requests-view-new-btn', filters: { view: 'Open', status: 'New' }, count: (s) => s.new },
  {
    tab: 'InProgress',
    label: 'In progress',
    testId: 'assigned-requests-view-in-progress-btn',
    filters: { view: 'Open', status: 'InProgress' },
    count: (s) => s.inProgress,
  },
  {
    tab: 'Waiting',
    label: 'Waiting',
    testId: 'assigned-requests-view-waiting-btn',
    filters: { view: 'Open', status: 'BlockedWaitingForApproval' },
    count: (s) => s.onHold,
  },
  { tab: 'AtRisk', label: 'At risk', testId: 'assigned-requests-view-at-risk-btn', filters: { view: 'AtRisk', status: '' }, count: (s) => s.atRisk },
  { tab: 'Overdue', label: 'Overdue', testId: 'assigned-requests-view-overdue-btn', filters: { view: 'Overdue', status: '' }, count: (s) => s.overdue },
  {
    tab: 'Resolved',
    label: 'Resolved',
    testId: 'assigned-requests-view-resolved-btn',
    filters: { view: 'Open', status: 'Resolved' },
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
  selector: 'app-assigned-requests-page',
  imports: [
    AvailabilityNote,
    EmptyState,
    ErrorState,
    Icon,
    PageHeader,
    Pagination,
    PriorityBadge,
    RequestFilterBar,
    RouterLink,
    SlaText,
    StatCard,
    StatusBadge,
    TableSkeleton,
  ],
  templateUrl: './assigned-requests-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AssignedRequestsPage {
  private readonly requestsService = inject(RequestsService);
  private readonly catalog = inject(CatalogService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly load$ = new Subject<AssignedRequestsFilters>();

  protected readonly filters = signal<AssignedRequestsFilters>(assignedFiltersFromParams(this.route.snapshot.queryParamMap));
  protected readonly loading = signal(true);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly result = signal<PagedResult<AssignedRequestItem> | null>(null);
  protected readonly summary = signal<AssignedSummary | null>(null);
  protected readonly subCategories = signal<SubCategoryFilterOption[]>([]);
  protected readonly filtered = computed(() => hasActiveAssignedFilters(this.filters()));
  protected readonly emptyMessage = computed(() => {
    const summary = this.summary();
    return summary && (!summary.isAvailable || summary.subCategories.length === 0)
      ? 'No new requests are assigned to you automatically at the moment.'
      : 'New requests in your sub-categories are assigned to you automatically.';
  });
  protected readonly tabs = TABS;
  /** The tab that matches the filters now. None for the answered requests: they have their own strip. */
  protected readonly currentTab = computed<QueueTab | null>(() => {
    const { view, status } = this.filters();
    return TABS.find((item) => item.filters.view === view && item.filters.status === status)?.tab ?? null;
  });

  constructor() {
    this.load$
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.errorMessage.set(null);
        }),
        switchMap((filters) =>
          this.requestsService.getAssigned(filters).pipe(
            tap((result) => this.result.set(result)),
            catchError((error: unknown) => {
              this.result.set(null);
              this.errorMessage.set(toApiProblem(error).detail ?? 'Your assigned requests could not be loaded.');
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
      .subscribe({ next: (items) => this.subCategories.set(items), error: () => undefined });
    this.requestsService
      .getAssignedSummary()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ next: (counts) => this.summary.set(counts), error: () => undefined });

    this.load$.next(this.filters());
  }

  protected load(): void {
    this.load$.next(this.filters());
  }

  protected update(patch: Partial<AssignedRequestsFilters>): void {
    // A status chosen in the list filter replaces the quick view, so the tabs always say what is listed.
    this.apply({ ...this.filters(), page: 1, ...(patch.status ? { view: 'Open' as const } : {}), ...patch });
  }

  /** Changes what is listed and keeps the search and the other filters. */
  protected selectTab(tab: QueueTab): void {
    const chosen = TABS.find((item) => item.tab === tab);
    if (chosen) {
      this.update(chosen.filters);
    }
  }

  /** Shows only the requests the requester has answered, or the open ones again. */
  protected showReplied(only: boolean): void {
    this.update({ view: only ? 'RequesterReplied' : 'Open', status: '' });
  }

  protected clear(): void {
    this.apply({ ...this.filters(), page: 1, view: 'Open', status: '', priority: '', subCategoryId: null, search: '', createdFrom: '', createdTo: '' });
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

  /** The ticket that needs work now gets the primary button. */
  protected isUrgent(row: AssignedRequestItem): boolean {
    return row.requesterReplied || row.status === 'InProgress' || row.sla.state === 'AtRisk' || row.sla.state === 'Overdue';
  }

  private apply(next: AssignedRequestsFilters): void {
    this.filters.set(next);
    void this.router.navigate([], { relativeTo: this.route, queryParams: assignedParamsFromFilters(next), replaceUrl: true });
    this.load$.next(next);
  }
}
