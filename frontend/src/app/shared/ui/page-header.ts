import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/** Page title with a one-line description. Put the primary action inside the element. */
@Component({
  selector: 'app-page-header',
  template: `
    <div class="flex flex-wrap items-end justify-between gap-gutter-md">
      <div class="flex flex-col gap-gutter-xs">
        <h1 class="font-headline text-headline-lg text-on-surface" [attr.data-testid]="titleTestId()">{{ heading() }}</h1>
        @if (subheading()) {
          <p class="font-body text-body-md text-on-surface-variant">{{ subheading() }}</p>
        }
      </div>
      <ng-content />
    </div>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PageHeader {
  readonly heading = input.required<string>();
  readonly subheading = input<string | null>(null);
  readonly titleTestId = input<string | null>(null);
}
