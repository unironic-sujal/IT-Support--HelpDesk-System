import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { Icon } from './icon';

/**
 * A labelled form control: label, the control (projected), then the error or a hint.
 * The control keeps its own data-testid. Add class "field-control" to inputs, selects and textareas.
 */
@Component({
  selector: 'app-field',
  imports: [Icon],
  template: `
    <label class="flex w-full flex-col gap-gutter-xs">
      <span class="flex items-center justify-between gap-gutter-sm">
        <span class="field-label">{{ label() }}@if (requirement()) { <span class="font-normal text-on-surface-variant"> ({{ requirement() }})</span> }</span>
        @if (counter()) {
          <span class="font-body text-body-sm tabular-nums text-on-surface-variant">{{ counter() }}</span>
        }
      </span>
      <ng-content />
      @if (error(); as message) {
        <span class="field-error" role="alert">
          <app-icon name="error" [size]="16" class="mt-px" />
          <span>{{ message }}</span>
        </span>
      } @else if (hint()) {
        <span class="field-hint" [attr.data-testid]="hintTestId()">{{ hint() }}</span>
      }
    </label>
  `,
  host: { class: 'block w-full' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Field {
  readonly label = input.required<string>();
  readonly requirement = input<string | null>(null);
  readonly hint = input<string | null>(null);
  readonly error = input<string | null>(null);
  readonly counter = input<string | null>(null);
  readonly hintTestId = input<string | null>(null);
}
