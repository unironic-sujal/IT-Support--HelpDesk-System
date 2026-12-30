import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Subject, catchError, finalize, of, switchMap, tap } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { CatalogService } from '../core/api/catalog.service';
import {
  AdminQuickView,
  AllRequestItem,
  AllRequestsFilters,
  AllRequestsSummary,
  DEFAULT_ALL_FILTERS,
  PagedResult,
  RequestSortField,
  SubCategoryFilterOption,
} from '../core/api/requests.models';
import { RequestsService } from '../core/api/requests.service';
import { RoutingAssignee } from '../core/api/routing.models';
import { RoutingService } from '../core/api/routing.service';
import { PriorityBadge } from '../shared/badges/priority-badge';
import { StatusBadge } from '../shared/badges/status-badge';
import { Icon } from '../shared/ui/icon';
import { IconName } from '../shared/ui/icon-names';
import { PageHeader } from '../shared/ui/page-header';
import { Pagination } from '../shared/ui/pagination';
import { EmptyState, ErrorState, TableSkeleton } from '../shared/ui/state-panels';
import { allFiltersFromParams, allParamsFromFilters, hasActiveAllFilters } from '../requests/all-query-params';
import { RequestFilterBar } from '../requests/request-filter-bar';

const FIRST_DIRECTION: Record<RequestSortField, boolean> = {
  Created: true,
  Reference: true,
  Priority: false,
  Status: false,
  Urgency: false,
};

interface QuickViewTab {
  view: AdminQuickView;
  label: string;
  count: (summary: AllRequestsSummary) => number;
  testId: string;
}

const PRIMARY_TABS: QuickViewTab[] = [
  { view: 'All', label: 'All', count: (s) => s.all, testId: 'all-requests-tab-all-btn' },
  { view: 'Open', label: 'Open', count: (s) => s.open, testId: 'all-requests-tab-open-btn' },
  { view: 'Unassigned', label: 'Unassigned', count: (s) => s.unassigned, testId: 'all-requests-tab-unassigned-btn' },
  { view: 'WaitingForApproval', label: 'Waiting for Approval', count: (s) => s.waitingForApproval, testId: 'all-requests-tab-waiting-btn' },
  { view: 'Overdue', label: 'Overdue', count: (s) => s.overdue, testId: 'all-requests-tab-overdue-btn' },
];

/**
 * What somebody has to act on: requests on hold that the Requester has answered, and Assignees who ask for theirs to be given to someone
 * else. Each tab shows while there are any, or while it is selected.
 */
const WHEN_ANY_TABS: QuickViewTab[] = [
  { view: 'RequesterReplied', label: 'Requester replied', count: (s) => s.requesterReplied, testId: 'all-requests-tab-replied-btn' },
  { view: 'ReassignAsked', label: 'Reassign asked', count: (s) => s.reassignAsked, testId: 'all-requests-tab-reassign-btn' },
];

/** Views the Dashboard links to. Their tab shows only while one of them is selected. */
const EXTRA_TABS: QuickViewTab[] = [
  { view: 'AtRisk', label: 'At risk', count: (s) => s.atRisk, testId: 'all-requests-tab-at-risk-btn' },
  { view: 'Reopened', label: 'Reopened', count: (s) => s.reopened, testId: 'all-requests-tab-reopened-btn' },
  { view: 'ApprovalWaitingTooLong', label: 'Approval waiting too long', count: (s) => s.approvalWaitingTooLong, testId: 'all-requests-tab-approval-late-btn' },
];

/** Every request in the help desk with quick views, filters and a way into each one (US-6.3, US-6.4 AC2). */
@Component({
  selector: 'app-all-requests-page',
  imports: [EmptyState, ErrorState, Icon, PageHeader, Pagination, PriorityBadge, RequestFilterBar, RouterLink, StatusBadge, TableSkeleton],
  templateUrl: './all-requests-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AllRequestsPage {
  private readonly requestsService = inject(RequestsService);
  private readonly catalog = inject(CatalogService);
  private readonly routingService = inject(RoutingService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly load$ = new Subject<AllRequestsFilters>();

  protected readonly filters = signal<AllRequestsFilters>(allFiltersFromParams(this.route.snapshot.queryParamMap));
  protected readonly loading = signal(true);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly result = signal<PagedResult<AllRequestItem> | null>(null);
  protected readonly summary = signal<AllRequestsSummary | null>(null);
  protected readonly subCategories = signal<SubCategoryFilterOption[]>([]);
  protected readonly assignees = signal<RoutingAssignee[]>([]);
  protected readonly tabs = computed(() => {
    const { view } = this.filters();
    const counts = this.summary();
    const whenAny = WHEN_ANY_TABS.filter((tab) => tab.view === view || (counts !== null && tab.count(counts) > 0));
    return [...PRIMARY_TABS, ...whenAny, ...EXTRA_TABS.filter((tab) => tab.view === view)];
  });

  protected readonly filtered = computed(() => hasActiveAllFilters(this.filters()));

  /** The value of the assignee dropdown: a person, "unassigned" or nothing. */
  protected readonly assigneeChoice = computed(() => {
    const current = this.filters();
    return current.assigneeId !== null ? String(current.assigneeId) : current.view === 'Unassigned' ? 'unassigned' : '';
  });

  constructor() {
    this.load$
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.errorMessage.set(null);
        }),
        switchMap((filters) =>
          this.requestsService.getAll(filters).pipe(
            tap((result) => this.result.set(result)),
            catchError((error: unknown) => {
              this.result.set(null);
              this.errorMessage.set(toApiProblem(error).detail ?? 'The requests could not be loaded.');
              return of(null);
            }),
            finalize(() => this.loading.set(false)),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();

    // A link to this page from the page itself (the assistant's, for one) changes the URL and not the page, so the filters follow the URL.
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const fromUrl = allFiltersFromParams(params);
      if (JSON.stringify(allParamsFromFilters(fromUrl)) !== JSON.stringify(allParamsFromFilters(this.filters()))) {
        this.filters.set(fromUrl);
        this.load$.next(fromUrl);
      }
    });

    this.catalog.getSubCategoryFilterOptions().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: (items) => this.subCategories.set(items), error: () => undefined });
    this.routingService.get().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: (routing) => this.assignees.set(routing.assignees), error: () => undefined });
    this.requestsService.getAllSummary().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: (counts) => this.summary.set(counts), error: () => undefined });

    this.load$.next(this.filters());
  }

  protected load(): void {
    this.load$.next(this.filters());
  }

  protected update(patch: Partial<AllRequestsFilters>): void {
    this.apply({ ...this.filters(), page: 1, ...patch });
  }

  protected selectView(view: AdminQuickView): void {
    this.update({ view, assigneeId: view === 'Unassigned' ? null : this.filters().assigneeId });
  }

  protected selectAssignee(event: Event): void {
    const choice = (event.target as HTMLSelectElement).value;
    if (choice === 'unassigned') {
      this.update({ view: 'Unassigned', assigneeId: null });
    } else {
      this.update({ view: this.filters().view === 'Unassigned' ? 'All' : this.filters().view, assigneeId: choice ? Number(choice) : null });
    }
  }

  protected clear(): void {
    this.apply({ ...DEFAULT_ALL_FILTERS, pageSize: this.filters().pageSize, sort: this.filters().sort, descending: this.filters().descending });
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

  /** What the Admin most likely wants to do with a row: give it to someone, move it, or just look. */
  protected actionFor(row: AllRequestItem): { label: string; primary: boolean } {
    if (row.status === 'Resolved') {
      return { label: 'Open', primary: false };
    }
    if (row.status === 'BlockedWaitingForApproval' && row.holdReason === 'Approval') {
      return { label: 'Inspect', primary: false };
    }

    return row.assigneeId === null ? { label: 'Assign', primary: true } : { label: 'Reassign', primary: false };
  }

  private apply(next: AllRequestsFilters): void {
    this.filters.set(next);
    void this.router.navigate([], { relativeTo: this.route, queryParams: allParamsFromFilters(next), replaceUrl: true });
    this.load$.next(next);
  }
}
