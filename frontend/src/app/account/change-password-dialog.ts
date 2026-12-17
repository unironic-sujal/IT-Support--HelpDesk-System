import { A11yModule } from '@angular/cdk/a11y';
import { ChangeDetectionStrategy, Component, inject, output } from '@angular/core';
import { Notifier } from '../core/ui/notifier';
import { Icon } from '../shared/ui/icon';
import { PasswordChangeForm } from './password-change-form';

/** Opened from the top bar: anyone signed in can choose a new password. They stay signed in here; their other sessions end. */
@Component({
  selector: 'app-change-password-dialog',
  imports: [A11yModule, Icon, PasswordChangeForm],
  template: `
    <div
      class="fixed inset-0 z-50 flex items-center justify-center bg-inverse-surface/40 p-gutter-md"
      data-testid="change-password-backdrop"
    >
      <div
        class="card flex max-h-[92vh] w-full max-w-lg flex-col overflow-hidden"
        role="dialog"
        aria-modal="true"
        aria-labelledby="change-password-title"
        cdkTrapFocus
        [cdkTrapFocusAutoCapture]="true"
        data-testid="change-password-dialog"
      >
        <header
          class="flex items-center justify-between border-b border-outline-variant px-gutter-lg py-gutter-md"
        >
          <h2
            id="change-password-title"
            class="font-title text-title-lg text-on-surface"
            data-testid="change-password-title-text"
          >
            Change password
          </h2>
          <button
            type="button"
            class="btn-ghost"
            (click)="closed.emit()"
            aria-label="Close"
            data-testid="change-password-close-btn"
          >
            <app-icon name="close" [size]="20" />
          </button>
        </header>

        <div class="flex flex-col gap-gutter-md overflow-y-auto p-gutter-lg">
          <p class="font-body text-body-md text-on-surface-variant">
            Choose a new password. You stay signed in here; anywhere else you are signed in, you
            will be asked to sign in again.
          </p>
          <app-password-change-form
            mode="change"
            [cancellable]="true"
            (changed)="done()"
            (cancelled)="closed.emit()"
          />
        </div>
      </div>
    </div>
  `,
  host: { '(document:keydown.escape)': 'closed.emit()' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ChangePasswordDialog {
  private readonly notifier = inject(Notifier);

  readonly closed = output<void>();

  protected done(): void {
    this.notifier.success('Your password was changed.');
    this.closed.emit();
  }
}
