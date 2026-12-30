import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { finalize } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { Routing, RoutingAssignee } from '../core/api/routing.models';
import { RoutingService } from '../core/api/routing.service';
import { Notifier } from '../core/ui/notifier';
import { Avatar } from '../shared/ui/avatar';
import { Icon } from '../shared/ui/icon';
import { PageHeader } from '../shared/ui/page-header';
import { Pagination } from '../shared/ui/pagination';
import { EmptyState, ErrorState, TableSkeleton } from '../shared/ui/state-panels';
import { AvailabilityMenu } from './availability-menu';
import { RoutingEditPanel } from './routing-edit-panel';
import {
  AvailabilityFilter,
  DEFAULT_ROUTING_FILTERS,
  RoutingFilters,
  RoutingSort,
  coverage,
  filterAssignees,
  inAvailability,
  listOf,
  newGaps,
} from './routing-rules';

const TABS: { filter: AvailabilityFilter; label: string }[] = [
  { filter: 'all', label: 'All' },
  { filter: 'available', label: 'Available' },
  { filter: 'unavailable', label: 'Unavailable' },
  { filter: 'inactive', label: 'Inactive' },
];

/** The sub-categories a row names before it says how many more there are. */
const SHOWN_LINKS = 2;

/**
 * Assignee routing and availability (US-8.2): who can take which sub-category and who is available right now. Availability saves as soon
 * as it is chosen and can be undone. What somebody handles is edited in a panel. Each save sends only that person.
 */
@Component({
  selector: 'app-routing-page',
  imports: [
    AvailabilityMenu,
    Avatar,
    DatePipe,
    EmptyState,
    ErrorState,
    Icon,
    PageHeader,
    Pagination,
    RoutingEditPanel,
    TableSkeleton,
  ],
  templateUrl: './routing-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoutingPage {
  private readonly routingService = inject(RoutingService);
  private readonly notifier = inject(Notifier);

  protected readonly loading = signal(true);
  protected readonly loadError = signal<string | null>(null);
  protected readonly routing = signal<Routing | null>(null);
  protected readonly filters = signal<RoutingFilters>(DEFAULT_ROUTING_FILTERS);
  protected readonly pageSize = signal(10);
  private readonly wantedPage = signal(1);
  private readonly busyIds = signal<ReadonlySet<number>>(new Set());
  private readonly editingId = signal<number | null>(null);

  private readonly assignees = computed(() => this.routing()?.assignees ?? []);
  protected readonly editing = computed(
    () => this.assignees().find((item) => item.id === this.editingId()) ?? null,
  );

  protected readonly tabs = computed(() =>
    TABS.map((tab) => ({
      ...tab,
      count: this.assignees().filter((item) => inAvailability(item, tab.filter)).length,
    })),
  );
  protected readonly cover = computed(() =>
    (this.routing()?.subCategories ?? []).map((item) => ({
      id: item.id,
      name: item.name,
      count: coverage(this.assignees(), item.id),
    })),
  );
  protected readonly gapCount = computed(
    () => this.cover().filter((item) => item.count === 0).length,
  );
  protected readonly chosenSubCategory = computed(
    () => this.cover().find((item) => item.id === this.filters().subCategoryId) ?? null,
  );
  protected readonly filtered = computed(() => {
    const { search, availability, subCategoryId } = this.filters();
    return search.trim() !== '' || availability !== 'all' || subCategoryId !== null;
  });

  protected readonly matches = computed(() => filterAssignees(this.assignees(), this.filters()));
  /** A change can take the last row off the last page, so the page shown never passes the end. */
  protected readonly page = computed(() =>
    Math.min(this.wantedPage(), Math.max(1, Math.ceil(this.matches().length / this.pageSize()))),
  );
  protected readonly rows = computed(() => {
    const names = new Map(
      (this.routing()?.subCategories ?? []).map((item) => [item.id, item.name]),
    );
    const busiest = Math.max(1, ...this.assignees().map((item) => item.openRequests));
    const start = (this.page() - 1) * this.pageSize();
    return this.matches()
      .slice(start, start + this.pageSize())
      .map((assignee) => {
        const handles = assignee.subCategoryIds.map((id) => names.get(id) ?? '').filter(Boolean);
        return {
          assignee,
          shown: handles.slice(0, SHOWN_LINKS),
          more: handles.slice(SHOWN_LINKS),
          load: Math.round((assignee.openRequests / busiest) * 100),
          busy: this.busyIds().has(assignee.id),
        };
      });
  });

  constructor() {
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.loadError.set(null);
    this.routingService
      .get()
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: (routing) => this.routing.set(routing),
        error: (error: unknown) =>
          this.loadError.set(toApiProblem(error).detail ?? 'The routing could not be loaded.'),
      });
  }

  protected update(patch: Partial<RoutingFilters>): void {
    this.filters.update((current) => ({ ...current, ...patch }));
    this.wantedPage.set(1);
  }

  protected clear(): void {
    this.update({ ...DEFAULT_ROUTING_FILTERS, sort: this.filters().sort });
  }

  protected toggleSubCategory(id: number): void {
    this.update({ subCategoryId: this.filters().subCategoryId === id ? null : id });
  }

  protected onSearch(event: Event): void {
    this.update({ search: (event.target as HTMLInputElement).value });
  }

  protected onSort(event: Event): void {
    this.update({ sort: (event.target as HTMLSelectElement).value as RoutingSort });
  }

  protected setPage(page: number): void {
    this.wantedPage.set(page);
  }

  protected setPageSize(size: number): void {
    this.pageSize.set(size);
    this.wantedPage.set(1);
  }

  protected edit(assignee: RoutingAssignee): void {
    this.editingId.set(assignee.id);
  }

  protected closePanel(): void {
    this.editingId.set(null);
  }

  protected onSaved(routing: Routing, assignee: RoutingAssignee): void {
    this.apply(routing, assignee.id);
    this.closePanel();
    this.notifier.success(
      `The routing of ${assignee.fullName} is saved. New requests follow it from now on.`,
    );
  }

  protected setAvailability(
    assignee: RoutingAssignee,
    isAvailable: boolean,
    undoing = false,
  ): void {
    if (this.busyIds().has(assignee.id)) {
      return;
    }

    this.setBusy(assignee.id, true);
    this.routingService
      .save([{ id: assignee.id, isAvailable }])
      .pipe(finalize(() => this.setBusy(assignee.id, false)))
      .subscribe({
        next: (routing) => {
          const before = this.routing();
          this.apply(routing, assignee.id);
          const gaps = before ? listOf(newGaps(before, { ...assignee, isAvailable })) : '';
          const message = `${assignee.fullName} is now ${isAvailable ? 'available' : 'unavailable'}.${gaps ? ` Nobody can take new requests for ${gaps}.` : ''}`;
          this.notifier.show(
            message,
            'success',
            undoing
              ? undefined
              : {
                  label: 'Undo',
                  run: () => this.setAvailability({ ...assignee, isAvailable }, !isAvailable, true),
                },
          );
        },
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          const reason =
            Object.values(problem.errors ?? {}).flat()[0] ?? problem.detail ?? 'Please try again.';
          this.notifier.error(
            `The availability of ${assignee.fullName} was not changed. ${reason}`,
          );
        },
      });
  }

  /** Takes over the person who was saved. Answers can arrive out of order, so one never puts back somebody else's older state. */
  private apply(answer: Routing, id: number): void {
    const changed = answer.assignees.find((item) => item.id === id);
    this.routing.update((current) =>
      current && changed
        ? {
            ...current,
            assignees: current.assignees.map((item) => (item.id === id ? changed : item)),
          }
        : answer,
    );
  }

  private setBusy(id: number, busy: boolean): void {
    this.busyIds.update((current) => {
      const next = new Set(current);
      if (busy) {
        next.add(id);
      } else {
        next.delete(id);
      }
      return next;
    });
  }
}
