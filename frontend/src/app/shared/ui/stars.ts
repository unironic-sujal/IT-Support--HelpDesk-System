import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

/** The outline of one star, drawn on a 24 by 24 grid. Inline, so no icon font is needed and the policy is not touched. */
export const STAR_PATH =
  'M12 17.27 18.18 21l-1.64-7.03L22 9.24l-7.19-.61L12 2 9.19 8.63 2 9.24l5.46 4.73L5.82 21z';

/** A read-only row of five stars, filled up to the value. The whole row is one image for a screen reader. */
@Component({
  selector: 'app-stars',
  template: `
    <span class="inline-flex items-center gap-0.5" role="img" [attr.aria-label]="label()">
      @for (position of positions; track position) {
        <svg
          viewBox="0 0 24 24"
          aria-hidden="true"
          [attr.width]="size()"
          [attr.height]="size()"
          [class]="position <= value() ? 'text-warning' : 'text-outline-variant'"
        >
          <path [attr.d]="path" fill="currentColor" />
        </svg>
      }
    </span>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Stars {
  readonly value = input.required<number>();
  readonly size = input(20);

  protected readonly positions = [1, 2, 3, 4, 5];
  protected readonly path = STAR_PATH;
  protected readonly label = computed(() => `${this.value()} out of 5 stars`);
}
