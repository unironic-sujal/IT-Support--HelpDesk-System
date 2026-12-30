import { CdkMenu, CdkMenuItemRadio, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { Icon } from '../shared/ui/icon';

const CHOICES = [
  { available: true, label: 'Available', hint: 'Gets new requests' },
  {
    available: false,
    label: 'Unavailable',
    hint: 'Gets no new requests and keeps the current ones',
  },
];

/** Whether an Assignee gets new requests, with a menu that says what each choice means. */
@Component({
  selector: 'app-availability-menu',
  imports: [CdkMenu, CdkMenuItemRadio, CdkMenuTrigger, Icon],
  template: `
    <button
      type="button"
      class="-ml-2.5 inline-flex items-center gap-gutter-sm rounded-sm border border-transparent py-1 pr-1.5 pl-2.5 font-body text-body-md whitespace-nowrap text-on-surface transition-colors duration-state-change hover:border-outline-variant hover:bg-surface-container-lowest aria-expanded:border-outline-variant aria-expanded:bg-surface-container-lowest aria-busy:opacity-60"
      [cdkMenuTriggerFor]="menu"
      [attr.aria-busy]="busy() || null"
      [attr.aria-label]="
        'Availability of ' + name() + ': ' + (available() ? 'Available' : 'Unavailable')
      "
      data-testid="routing-availability-btn"
    >
      <span
        aria-hidden="true"
        class="h-2 w-2 shrink-0 rounded-full"
        [class]="available() ? 'bg-success' : 'border-2 border-warning'"
      ></span>
      {{ available() ? 'Available' : 'Unavailable' }}
      <app-icon name="expand_more" [size]="16" class="text-on-surface-variant" />
    </button>

    <ng-template #menu>
      <div
        cdkMenu
        [attr.aria-label]="'Availability of ' + name()"
        class="my-1 flex w-72 max-w-[calc(100vw-32px)] flex-col rounded-md border border-outline-variant bg-surface-container-lowest p-1.5 shadow-lg"
        data-testid="routing-availability-menu"
      >
        @for (choice of choices; track choice.label) {
          <button
            type="button"
            cdkMenuItemRadio
            [cdkMenuItemChecked]="choice.available === available()"
            (cdkMenuItemTriggered)="choose(choice.available)"
            class="flex w-full items-start gap-gutter-sm rounded-sm px-2.5 py-2 text-left hover:bg-surface-container-low focus-visible:bg-surface-container-low"
            [attr.data-testid]="
              choice.available ? 'routing-set-available-btn' : 'routing-set-unavailable-btn'
            "
          >
            <span
              aria-hidden="true"
              class="mt-1.5 h-2 w-2 shrink-0 rounded-full"
              [class]="choice.available ? 'bg-success' : 'border-2 border-warning'"
            ></span>
            <span class="flex flex-1 flex-col">
              <span class="font-label text-label-lg text-on-surface">{{ choice.label }}</span>
              <span class="font-body text-body-sm text-on-surface-variant">{{ choice.hint }}</span>
            </span>
            @if (choice.available === available()) {
              <app-icon name="check" [size]="18" class="text-primary" />
            }
          </button>
        }
      </div>
    </ng-template>
  `,
  host: { class: 'inline-block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AvailabilityMenu {
  readonly name = input.required<string>();
  readonly available = input.required<boolean>();
  /** While a choice is being saved. The button is not disabled, because that would take the keyboard focus away from it. */
  readonly busy = input(false);

  readonly availableChange = output<boolean>();

  protected readonly choices = CHOICES;

  protected choose(available: boolean): void {
    if (available !== this.available()) {
      this.availableChange.emit(available);
    }
  }
}
