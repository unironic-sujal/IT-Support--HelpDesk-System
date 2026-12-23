import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { ThemeService } from './core/ui/theme.service';
import { ToastHost } from './shared/ui/toast-host';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, ToastHost],
  template: `
    <router-outlet />
    <app-toast-host />
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {
  /** Started with the app, so a page without the toggle follows the device and the other tabs too. */
  protected readonly theme = inject(ThemeService);
}
