import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';

export const PAGE_SIZES = [10, 25, 50] as const;

@Component({
  selector: 'app-pagination',
  template: `
    <div class="flex flex-wrap items-center justify-between gap-gutter-md border-t border-outline-variant bg-surface-container-low px-gutter-md py-3">
      <span class="font-body text-body-sm tabular-nums text-on-surface-variant" data-testid="pagination-summary-text">{{ summary() }}</span>
      <div class="flex items-center gap-gutter-md">
        <label class="flex items-center gap-gutter-sm font-body text-body-sm text-on-surface-variant">
          Rows
          <select
            class="rounded-sm border border-outline-variant bg-surface-container-lowest py-1 pr-8 pl-gutter-sm text-body-sm text-on-surface focus:border-primary focus:ring-1 focus:ring-primary"
            [value]="pageSize()"
            (change)="changeSize($event)"
            aria-label="Rows per page"
            data-testid="pagination-page-size-select"
          >
            @for (size of sizes; track size) {
              <option [value]="size" [selected]="size === pageSize()">{{ size }}</option>
            }
          </select>
        </label>
        <div class="flex items-center gap-gutter-sm">
          <button type="button" class="btn-secondary py-1.5" [disabled]="page() <= 1" (click)="pageChange.emit(page() - 1)" data-testid="pagination-previous-btn">
            Previous
          </button>
          <button type="button" class="btn-secondary py-1.5" [disabled]="page() >= pageCount()" (click)="pageChange.emit(page() + 1)" data-testid="pagination-next-btn">
            Next
          </button>
        </div>
      </div>
    </div>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Pagination {
  readonly page = input.required<number>();
  readonly pageSize = input.required<number>();
  readonly total = input.required<number>();
  readonly noun = input('requests');

  readonly pageChange = output<number>();
  readonly pageSizeChange = output<number>();

  protected readonly sizes = PAGE_SIZES;
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.total() / this.pageSize())));
  protected readonly summary = computed(() => {
    const total = this.total();
    if (total === 0) {
      return `No ${this.noun()}`;
    }

    const first = (this.page() - 1) * this.pageSize() + 1;
    const last = Math.min(total, this.page() * this.pageSize());
    return `Showing ${first} to ${last} of ${total} ${this.noun()}`;
  });

  protected changeSize(event: Event): void {
    this.pageSizeChange.emit(Number((event.target as HTMLSelectElement).value));
  }
}
