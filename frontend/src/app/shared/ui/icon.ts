import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { IconName } from './icon-names';

/** A Material Symbol from the bundled subset font. Decorative: it is hidden from screen readers. */
@Component({
  selector: 'app-icon',
  template: `<span class="material-symbols-outlined" [style.fontSize.px]="size()" aria-hidden="true">{{ name() }}</span>`,
  host: { class: 'inline-flex shrink-0 items-center justify-center leading-none' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Icon {
  readonly name = input.required<IconName>();
  readonly size = input(18);
}
