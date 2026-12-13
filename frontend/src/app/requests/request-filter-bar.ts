import { ChangeDetectionStrategy, Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject, debounceTime } from 'rxjs';
import { Priority, RequestListFilters, RequestStatus, SubCategoryFilterOption } from '../core/api/requests.models';
import { Icon } from '../shared/ui/icon';
import { hasActiveFilters } from './list-query-params';

const SEARCH_DEBOUNCE_MS = 300;

/**
 * Search, status, priority, sub-category and date filters shared by every request list (US-6.4).
 * A page can add its own filter by projecting a control with the attribute filter-extra.
 * It never loads anything itself: it reports a change and the page decides.
 */
@Component({
  selector: 'app-request-filter-bar',
  imports: [Icon],
  template: `
    <section class="card flex flex-col gap-gutter-md p-gutter-md" aria-label="Filter requests">
      <div class="flex flex-wrap items-center justify-between gap-gutter-md">
        <div class="relative flex min-w-[260px] max-w-md flex-1 items-center">
          <app-icon name="search" [size]="18" class="pointer-events-none absolute left-3 text-on-surface-variant" />
          <input
            type="search"
            class="field-control pl-10"
            [placeholder]="searchPlaceholder()"
            aria-label="Search requests"
            [value]="filters().search"
            (input)="onSearch($event)"
            data-testid="filter-search-input"
          />
        </div>

        <div class="flex flex-wrap items-center gap-gutter-sm">
          <ng-content select="[filter-extra]" />
          <select
            class="field-control w-auto shrink-0"
            aria-label="Filter by status"
            (change)="change({ status: value($event) })"
            data-testid="filter-status-select"
          >
            <option value="" [selected]="!filters().status">{{ allStatusesLabel() }}</option>
            @for (option of statuses; track option.value) {
              <option [value]="option.value" [selected]="filters().status === option.value">{{ option.label }}</option>
            }
          </select>

          <select
            class="field-control w-auto min-w-40 shrink-0"
            aria-label="Filter by priority"
            (change)="change({ priority: value($event) })"
            data-testid="filter-priority-select"
          >
            <option value="" [selected]="!filters().priority">All priorities</option>
            @for (option of priorities; track option) {
              <option [value]="option" [selected]="filters().priority === option">{{ option }}</option>
            }
          </select>

          @if (subCategories().length > 0) {
            <select
              class="field-control w-auto max-w-[220px] shrink-0"
              aria-label="Filter by sub-category"
              (change)="change({ subCategoryId: numberValue($event) })"
              data-testid="filter-subcategory-select"
            >
              <option value="" [selected]="!filters().subCategoryId">All sub-categories</option>
              @for (item of subCategories(); track item.id) {
                <option [value]="item.id" [selected]="filters().subCategoryId === item.id">{{ item.name }}{{ item.isActive ? '' : ' (inactive)' }}</option>
              }
            </select>
          }

          <button
            type="button"
            class="btn-secondary"
            [attr.aria-expanded]="datesOpen() || hasDates()"
            (click)="datesOpen.set(!datesOpen())"
            data-testid="filter-dates-toggle-btn"
          >
            <app-icon name="calendar_month" [size]="16" class="text-on-surface-variant" />
            Dates
          </button>

          @if (active()) {
            <button type="button" class="btn-ghost" (click)="clear.emit()" data-testid="filter-clear-btn">
              <app-icon name="filter_list_off" [size]="16" />
              Clear filters
            </button>
          }
        </div>
      </div>

      @if (datesOpen() || hasDates()) {
        <div class="flex flex-wrap items-center gap-gutter-md border-t border-outline-variant pt-gutter-md">
          <label class="flex items-center gap-gutter-sm font-label text-label-md text-on-surface">
            Created from
            <input
              type="date"
              class="field-control w-auto font-mono text-mono-md"
              [value]="filters().createdFrom"
              [max]="filters().createdTo || null"
              (change)="change({ createdFrom: value($event) })"
              data-testid="filter-created-from-input"
            />
          </label>
          <label class="flex items-center gap-gutter-sm font-label text-label-md text-on-surface">
            to
            <input
              type="date"
              class="field-control w-auto font-mono text-mono-md"
              [value]="filters().createdTo"
              [min]="filters().createdFrom || null"
              (change)="change({ createdTo: value($event) })"
              data-testid="filter-created-to-input"
            />
          </label>
        </div>
      }
    </section>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RequestFilterBar {
  readonly filters = input.required<RequestListFilters>();
  readonly subCategories = input<SubCategoryFilterOption[]>([]);
  readonly searchPlaceholder = input('Search by reference (IT-000012) or title...');
  readonly allStatusesLabel = input('All statuses');

  readonly filtersChange = output<Partial<RequestListFilters>>();
  readonly clear = output<void>();

  protected readonly datesOpen = signal(false);
  protected readonly statuses: { value: RequestStatus; label: string }[] = [
    { value: 'New', label: 'New' },
    { value: 'InProgress', label: 'In Progress' },
    { value: 'BlockedWaitingForApproval', label: 'Blocked / Waiting' },
    { value: 'Resolved', label: 'Resolved' },
  ];
  protected readonly priorities: Priority[] = ['Critical', 'High', 'Medium', 'Low'];

  private readonly search$ = new Subject<string>();

  constructor() {
    this.search$
      .pipe(debounceTime(SEARCH_DEBOUNCE_MS), takeUntilDestroyed(inject(DestroyRef)))
      .subscribe((search) => {
        if (search !== this.filters().search) {
          this.filtersChange.emit({ search });
        }
      });
  }

  protected active(): boolean {
    return hasActiveFilters(this.filters());
  }

  protected hasDates(): boolean {
    return !!(this.filters().createdFrom || this.filters().createdTo);
  }

  protected change(patch: Partial<RequestListFilters>): void {
    this.filtersChange.emit(patch);
  }

  protected onSearch(event: Event): void {
    this.search$.next((event.target as HTMLInputElement).value);
  }

  protected value(event: Event): never {
    return (event.target as HTMLInputElement | HTMLSelectElement).value as never;
  }

  protected numberValue(event: Event): number | null {
    const raw = (event.target as HTMLSelectElement).value;
    return raw ? Number(raw) : null;
  }
}
