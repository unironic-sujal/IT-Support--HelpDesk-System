import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { Icon } from './icon';
import { IconName } from './icon-names';

/** Nothing to show yet. Put an action (a link or button) inside the element. */
@Component({
  selector: 'app-empty-state',
  imports: [Icon],
  template: `
    <div class="flex flex-col items-center gap-gutter-sm px-gutter-lg py-section text-center">
      <div class="flex h-12 w-12 items-center justify-center rounded-full bg-surface-variant text-primary">
        <app-icon [name]="icon()" [size]="24" />
      </div>
      <h2 class="font-title text-title-lg text-on-surface" [attr.data-testid]="headingTestId() ?? 'empty-state-title-text'">{{ heading() }}</h2>
      @if (message()) {
        <p class="max-w-md font-body text-body-md text-on-surface-variant" data-testid="empty-state-message-text">{{ message() }}</p>
      }
      <div class="mt-gutter-sm flex flex-wrap justify-center gap-gutter-sm"><ng-content /></div>
    </div>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class EmptyState {
  readonly icon = input<IconName>('inbox');
  readonly heading = input.required<string>();
  readonly headingTestId = input<string | null>(null);
  readonly message = input<string | null>(null);
}

/** A failed load, with a retry button. */
@Component({
  selector: 'app-error-state',
  imports: [Icon],
  template: `
    <div class="flex flex-col items-center gap-gutter-sm px-gutter-lg py-section text-center" role="alert">
      <div class="flex h-12 w-12 items-center justify-center rounded-full bg-error-container text-on-error-container">
        <app-icon name="cloud_off" [size]="24" />
      </div>
      <h2 class="font-title text-title-lg text-on-surface">{{ heading() }}</h2>
      <p class="max-w-md font-body text-body-md text-on-surface-variant" data-testid="error-state-message-text">{{ message() }}</p>
      @if (retryable()) {
        <button type="button" class="btn-secondary mt-gutter-sm" (click)="retry.emit()" data-testid="error-state-retry-btn">
          <app-icon name="refresh" [size]="16" />
          Try again
        </button>
      }
    </div>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ErrorState {
  readonly heading = input('Something went wrong');
  readonly message = input.required<string>();
  readonly retryable = input(true);

  readonly retry = output<void>();
}

/** Grey placeholder rows while a list loads. */
@Component({
  selector: 'app-table-skeleton',
  template: `
    <div class="divide-y divide-outline-variant" aria-busy="true" aria-label="Loading">
      @for (row of rows(); track row) {
        <div class="flex items-center gap-gutter-md px-gutter-md py-4">
          <span class="h-4 w-20 animate-[skeleton-pulse_1.4s_ease-in-out_infinite] rounded-sm bg-surface-container-high"></span>
          <span class="h-4 flex-1 animate-[skeleton-pulse_1.4s_ease-in-out_infinite] rounded-sm bg-surface-container-high"></span>
          <span class="h-5 w-16 animate-[skeleton-pulse_1.4s_ease-in-out_infinite] rounded-sm bg-surface-container-high"></span>
          <span class="h-5 w-24 animate-[skeleton-pulse_1.4s_ease-in-out_infinite] rounded-sm bg-surface-container-high"></span>
        </div>
      }
    </div>
  `,
  host: { class: 'block', 'data-testid': 'table-skeleton' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TableSkeleton {
  readonly count = input(5);

  protected rows() {
    return Array.from({ length: this.count() }, (_, index) => index);
  }
}
