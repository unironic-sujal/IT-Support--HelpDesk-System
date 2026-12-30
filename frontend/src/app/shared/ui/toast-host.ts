import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { Notifier, ToastTone } from '../../core/ui/notifier';
import { IconName } from './icon-names';
import { Icon } from './icon';

const ICONS: Record<ToastTone, IconName> = { info: 'info', success: 'check_circle', error: 'error' };

@Component({
  selector: 'app-toast-host',
  imports: [Icon],
  template: `
    <div class="pointer-events-none fixed right-gutter-lg bottom-gutter-lg z-50 flex w-full max-w-sm flex-col gap-gutter-sm" aria-live="polite">
      @for (toast of notifier.toasts(); track toast.id) {
        <div
          class="animate-enter pointer-events-auto flex items-start gap-gutter-sm rounded-md bg-inverse-surface px-gutter-md py-gutter-sm text-inverse-on-surface"
          role="status"
          data-testid="toast-item"
        >
          <app-icon [name]="icon(toast.tone)" [size]="20" class="mt-0.5 text-inverse-primary" />
          <p class="flex-1 font-body text-body-md" data-testid="toast-text">{{ toast.message }}</p>
          @if (toast.action; as action) {
            <button type="button" class="rounded-sm px-1 font-label text-label-lg text-inverse-primary hover:underline" (click)="notifier.act(toast)" data-testid="toast-action-btn">{{ action.label }}</button>
          }
          <button
            type="button"
            class="rounded-sm p-0.5 text-inverse-on-surface/70 transition-colors hover:text-inverse-on-surface"
            aria-label="Dismiss message"
            (click)="notifier.dismiss(toast.id)"
            data-testid="toast-dismiss-btn"
          >
            <app-icon name="close" [size]="18" />
          </button>
        </div>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ToastHost {
  protected readonly notifier = inject(Notifier);

  protected icon(tone: ToastTone): IconName {
    return ICONS[tone];
  }
}
