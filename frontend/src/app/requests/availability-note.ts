import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { Icon } from '../shared/ui/icon';

/**
 * Tells an Assignee whether new requests come to them, and for which sub-categories. An Admin decides both (US-8.2), so there is
 * nothing to change here: when no new requests come, it says why and whom to ask.
 */
@Component({
  selector: 'app-availability-note',
  imports: [Icon],
  template: `
    <section
      class="flex flex-wrap items-center gap-x-gutter-md gap-y-gutter-sm"
      [class]="
        receiving()
          ? ''
          : 'rounded-md border border-warning/40 bg-warning-container px-gutter-md py-gutter-sm text-on-warning-container'
      "
      aria-label="Your availability"
      data-testid="availability-note"
    >
      <span
        class="inline-flex shrink-0 items-center gap-1 rounded-full border px-2.5 py-0.5 font-label text-label-md"
        [class]="
          available()
            ? 'border-success/30 bg-success-container text-on-success-container'
            : 'border-warning/40 bg-surface-container-lowest text-on-surface'
        "
        data-testid="availability-status-text"
      >
        <app-icon [name]="available() ? 'check_circle' : 'person_off'" [size]="16" />
        {{ available() ? 'Available' : 'Unavailable' }}
      </span>
      <p
        class="min-w-0 flex-1 basis-64 font-body text-body-sm"
        [class.text-on-surface-variant]="receiving()"
        data-testid="availability-detail-text"
      >
        {{ detail() }}
      </p>
    </section>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AvailabilityNote {
  readonly available = input.required<boolean>();
  /** The names of the active sub-categories this Assignee handles. */
  readonly subCategories = input.required<string[]>();

  protected readonly receiving = computed(
    () => this.available() && this.subCategories().length > 0,
  );

  protected readonly detail = computed(() => {
    if (!this.available()) {
      return 'New requests are not assigned to you automatically. You keep the ones you have, and an Admin can still give you one. Ask an Admin if this should change.';
    }

    return this.subCategories().length > 0
      ? `New requests can be assigned to you for: ${this.subCategories().join(', ')}.`
      : 'No sub-categories are linked to you, so new requests are not assigned to you automatically. Ask an Admin to link you.';
  });
}
