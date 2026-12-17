import { A11yModule } from '@angular/cdk/a11y';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { finalize, startWith } from 'rxjs';
import { toApiProblem } from '../../core/api/api-problem';
import { applyServerErrors } from '../../core/api/apply-server-errors';
import { UserRecord } from '../../core/api/users.models';
import { UsersService } from '../../core/api/users.service';
import { visibleError } from '../../core/forms/error-text';
import { generatePassword, passwordChecklist, passwordRule } from '../../core/forms/password-rule';
import { Notifier } from '../../core/ui/notifier';
import { Field } from '../../shared/ui/field';
import { Icon } from '../../shared/ui/icon';

/**
 * Unlocks an account and, if wanted, sets a new temporary password (US-2.3). In "password" mode the password is
 * required; in "unlock" mode it is optional, so an Admin can unlock without touching the password.
 */
@Component({
  selector: 'app-user-password-dialog',
  imports: [A11yModule, Field, Icon, ReactiveFormsModule],
  template: `
    <div class="fixed inset-0 z-50 flex items-center justify-center bg-inverse-surface/40 p-gutter-md" data-testid="user-password-backdrop">
      <div
        class="card flex max-h-[92vh] w-full max-w-lg flex-col overflow-hidden"
        role="dialog"
        aria-modal="true"
        aria-labelledby="user-password-title"
        cdkTrapFocus
        [cdkTrapFocusAutoCapture]="true"
        data-testid="user-password-dialog"
      >
        <header class="flex items-center justify-between border-b border-outline-variant px-gutter-lg py-gutter-md">
          <h2 id="user-password-title" class="font-title text-title-lg text-on-surface" data-testid="user-password-title-text">
            {{ mode() === 'unlock' ? 'Unlock account' : 'Set a temporary password' }}
          </h2>
          <button type="button" class="btn-ghost" (click)="close()" aria-label="Close" data-testid="user-password-close-btn"><app-icon name="close" [size]="20" /></button>
        </header>

        <form class="flex flex-col gap-gutter-md overflow-y-auto p-gutter-lg" [formGroup]="form" (ngSubmit)="submit()" novalidate>
          <p class="font-body text-body-md text-on-surface-variant" data-testid="user-password-intro-text">
            @if (mode() === 'unlock') {
              {{ user().fullName }} is locked after {{ user().maxFailedAttempts }} failed sign-ins. Unlocking lets them sign in at once. You can also give them a new temporary password.
            } @else {
              Set a temporary password for {{ user().fullName }}. It also unlocks the account if it is locked, and signs them out wherever they are signed in.
            }
          </p>

          @if (formError(); as message) {
            <div role="alert" class="flex items-start gap-gutter-sm rounded-md border border-error/30 bg-error-container p-gutter-md text-on-error-container">
              <app-icon name="error" [size]="20" />
              <p class="font-body text-body-md" data-testid="user-password-error-text">{{ message }}</p>
            </div>
          }

          <app-field [label]="mode() === 'unlock' ? 'New temporary password' : 'Temporary password'" [requirement]="mode() === 'unlock' ? 'optional' : null" [error]="visibleError(form.controls.password, 'Password')">
            <div class="flex gap-gutter-sm">
              <input
                class="field-control"
                [type]="showPassword() ? 'text' : 'password'"
                formControlName="password"
                autocomplete="new-password"
                maxlength="128"
                data-testid="user-password-input"
              />
              <button type="button" class="btn-secondary shrink-0" (click)="generate()" data-testid="user-password-generate-btn"><app-icon name="key" [size]="18" />Generate</button>
              <button
                type="button"
                class="btn-ghost shrink-0"
                (click)="showPassword.set(!showPassword())"
                [attr.aria-label]="showPassword() ? 'Hide password' : 'Show password'"
                data-testid="user-password-toggle-btn"
              >
                <app-icon [name]="showPassword() ? 'visibility_off' : 'visibility'" [size]="20" />
              </button>
            </div>
          </app-field>

          <ul class="grid grid-cols-1 gap-x-gutter-md gap-y-1 sm:grid-cols-2" aria-label="Password rule">
            @for (item of checklist(); track item.label) {
              <li class="flex items-center gap-gutter-xs font-body text-body-sm" [class]="item.met ? 'text-success' : 'text-on-surface-variant'">
                <app-icon [name]="item.met ? 'check_circle' : 'schedule'" [size]="16" />
                {{ item.label }}
              </li>
            }
          </ul>
          <p class="font-body text-body-sm text-on-surface-variant">The password is stored hashed and is never shown again. Share it with the person safely. They choose their own password the next time they sign in.</p>

          <div class="flex flex-wrap justify-end gap-gutter-sm">
            <button type="button" class="btn-ghost" (click)="close()" [disabled]="saving()" data-testid="user-password-cancel-btn">Cancel</button>
            <button type="submit" class="btn-primary" [disabled]="saving()" data-testid="user-password-submit-btn">
              <app-icon [name]="mode() === 'unlock' && !hasPassword() ? 'lock_open' : 'key'" [size]="18" />
              {{ saving() ? 'Saving…' : buttonLabel() }}
            </button>
          </div>
        </form>
      </div>
    </div>
  `,
  host: { '(document:keydown.escape)': 'close()' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UserPasswordDialog implements OnInit {
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly usersService = inject(UsersService);
  private readonly notifier = inject(Notifier);

  readonly user = input.required<UserRecord>();
  readonly mode = input<'unlock' | 'password'>('unlock');

  readonly saved = output<UserRecord>();
  readonly closed = output<void>();

  protected readonly visibleError = visibleError;
  protected readonly saving = signal(false);
  protected readonly formError = signal<string | null>(null);
  protected readonly showPassword = signal(false);

  protected readonly form = this.formBuilder.group({ password: [''] });

  private readonly passwordText = toSignal(this.form.controls.password.valueChanges.pipe(startWith('')), { initialValue: '' });
  protected readonly checklist = computed(() => passwordChecklist(this.passwordText()));
  protected readonly hasPassword = computed(() => this.passwordText().length > 0);
  protected readonly buttonLabel = computed(() => {
    if (this.mode() === 'password') {
      return 'Set password';
    }

    return this.hasPassword() ? 'Unlock and set password' : 'Unlock';
  });

  ngOnInit(): void {
    this.form.controls.password.addValidators(this.mode() === 'password' ? [Validators.required, passwordRule] : [passwordRule]);
  }

  protected generate(): void {
    this.form.controls.password.setValue(generatePassword());
    this.form.controls.password.markAsTouched();
    this.showPassword.set(true);
  }

  protected close(): void {
    if (!this.saving()) {
      this.closed.emit();
    }
  }

  protected submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const password = this.form.controls.password.value;
    const user = this.user();
    this.saving.set(true);
    this.formError.set(null);

    const request = password ? this.usersService.setPassword(user.id, password) : this.usersService.unlock(user.id);
    request.pipe(finalize(() => this.saving.set(false))).subscribe({
      next: (saved) => {
        this.notifier.success(password ? `A new password is set for ${user.fullName} and the account is unlocked.` : `${user.fullName} can sign in again.`);
        this.saved.emit(saved);
      },
      error: (error: unknown) => {
        const problem = toApiProblem(error);
        const unmatched = applyServerErrors(this.form, { ...problem, errors: remap(problem.errors) });
        this.formError.set(unmatched[0] ?? (problem.errors ? null : (problem.detail ?? 'The change could not be saved.')));
      },
    });
  }
}

/** The API names the field "newPassword"; the form calls it "password". */
function remap(errors: Record<string, string[]> | undefined): Record<string, string[]> | undefined {
  if (!errors) {
    return errors;
  }

  const { newPassword, ...rest } = errors;
  return newPassword ? { ...rest, password: newPassword } : rest;
}
