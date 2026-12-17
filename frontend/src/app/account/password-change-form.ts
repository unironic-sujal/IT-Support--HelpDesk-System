import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  afterNextRender,
  computed,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import {
  NonNullableFormBuilder,
  ReactiveFormsModule,
  ValidatorFn,
  Validators,
} from '@angular/forms';
import { finalize, startWith } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { applyServerErrors } from '../core/api/apply-server-errors';
import { AuthUser } from '../core/auth/auth.models';
import { AuthService } from '../core/auth/auth.service';
import { visibleError } from '../core/forms/error-text';
import { passwordChecklist, passwordRule } from '../core/forms/password-rule';
import { Field } from '../shared/ui/field';
import { Icon } from '../shared/ui/icon';

/**
 * A person choosing their own password: the current one, the new one twice, and the rule shown as a checklist.
 * "first" is the screen shown at the first sign-in, where the current password is the one an Admin gave; "change" is the
 * dialog opened from the top bar, which can be cancelled.
 */
@Component({
  selector: 'app-password-change-form',
  imports: [Field, Icon, ReactiveFormsModule],
  template: `
    <form
      class="flex flex-col gap-gutter-md"
      [formGroup]="form"
      (ngSubmit)="submit()"
      novalidate
      data-testid="password-change-form"
    >
      @if (formError(); as message) {
        <div
          role="alert"
          class="flex items-start gap-gutter-sm rounded-md border border-error/30 bg-error-container p-gutter-md text-on-error-container"
        >
          <app-icon name="error" [size]="20" />
          <p class="font-body text-body-md" data-testid="password-change-error-text">
            {{ message }}
          </p>
        </div>
      }

      <app-field
        [label]="mode() === 'first' ? 'Password you were given' : 'Current password'"
        [error]="visibleError(form.controls.currentPassword, 'Current password')"
      >
        <input
          class="field-control"
          [type]="showPassword() ? 'text' : 'password'"
          formControlName="currentPassword"
          autocomplete="current-password"
          maxlength="128"
          data-testid="password-change-current-input"
        />
      </app-field>

      <app-field
        label="New password"
        [error]="visibleError(form.controls.newPassword, 'New password')"
      >
        <div class="flex gap-gutter-sm">
          <input
            class="field-control"
            [type]="showPassword() ? 'text' : 'password'"
            formControlName="newPassword"
            autocomplete="new-password"
            maxlength="128"
            data-testid="password-change-new-input"
          />
          <button
            type="button"
            class="btn-ghost shrink-0"
            (click)="showPassword.set(!showPassword())"
            [attr.aria-label]="showPassword() ? 'Hide passwords' : 'Show passwords'"
            [attr.aria-pressed]="showPassword()"
            data-testid="password-change-toggle-btn"
          >
            <app-icon [name]="showPassword() ? 'visibility_off' : 'visibility'" [size]="20" />
          </button>
        </div>
      </app-field>

      <ul
        class="grid grid-cols-1 gap-x-gutter-md gap-y-1 sm:grid-cols-2"
        aria-label="Password rule"
        data-testid="password-change-rule"
      >
        @for (item of checklist(); track item.label) {
          <li
            class="flex items-center gap-gutter-xs font-body text-body-sm"
            [class]="item.met ? 'text-success' : 'text-on-surface-variant'"
          >
            <app-icon [name]="item.met ? 'check_circle' : 'schedule'" [size]="16" />
            {{ item.label }}
          </li>
        }
      </ul>

      <app-field
        label="Repeat the new password"
        [error]="visibleError(form.controls.confirmPassword, 'Repeating the password')"
      >
        <input
          class="field-control"
          [type]="showPassword() ? 'text' : 'password'"
          formControlName="confirmPassword"
          autocomplete="new-password"
          maxlength="128"
          data-testid="password-change-confirm-input"
        />
      </app-field>

      <div class="flex flex-wrap justify-end gap-gutter-sm">
        @if (cancellable()) {
          <button
            type="button"
            class="btn-ghost"
            (click)="cancelled.emit()"
            [disabled]="saving()"
            data-testid="password-change-cancel-btn"
          >
            Cancel
          </button>
        }
        <button
          type="submit"
          class="btn-primary"
          [disabled]="saving()"
          data-testid="password-change-submit-btn"
        >
          <app-icon name="key" [size]="18" />
          {{
            saving()
              ? 'Saving…'
              : mode() === 'first'
                ? 'Set password and continue'
                : 'Change password'
          }}
        </button>
      </div>
    </form>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PasswordChangeForm {
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly auth = inject(AuthService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly mode = input<'first' | 'change'>('change');
  readonly cancellable = input(false);

  readonly changed = output<AuthUser>();
  readonly cancelled = output<void>();

  protected readonly visibleError = visibleError;
  protected readonly saving = signal(false);
  protected readonly formError = signal<string | null>(null);
  protected readonly showPassword = signal(false);

  private readonly differentFromCurrent: ValidatorFn = (control) =>
    control.value && control.value === this.form.controls.currentPassword.value
      ? { password: 'Choose a password that is different from your current one.' }
      : null;

  private readonly sameAsNew: ValidatorFn = (control) =>
    control.value && control.value !== this.form.controls.newPassword.value
      ? { password: 'The two passwords do not match.' }
      : null;

  protected readonly form = this.formBuilder.group({
    currentPassword: ['', [Validators.required, Validators.maxLength(128)]],
    // The rule's own message goes last, so that it wins over "different from the current one" when both apply.
    newPassword: ['', [Validators.required, this.differentFromCurrent, passwordRule]],
    confirmPassword: ['', [Validators.required, this.sameAsNew]],
  });

  private readonly newPasswordText = toSignal(
    this.form.controls.newPassword.valueChanges.pipe(startWith('')),
    { initialValue: '' },
  );
  protected readonly checklist = computed(() => passwordChecklist(this.newPasswordText()));

  constructor() {
    this.form.controls.currentPassword.valueChanges
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.form.controls.newPassword.updateValueAndValidity());
    this.form.controls.newPassword.valueChanges
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.form.controls.confirmPassword.updateValueAndValidity());
    afterNextRender(() => this.host.nativeElement.querySelector('input')?.focus());
  }

  protected submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const { currentPassword, newPassword } = this.form.getRawValue();
    this.saving.set(true);
    this.formError.set(null);

    this.auth
      .changePassword({ currentPassword, newPassword })
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe({
        next: (user) => this.changed.emit(user),
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          const unmatched = applyServerErrors(this.form, problem);
          this.formError.set(
            unmatched[0] ??
              (problem.errors ? null : (problem.detail ?? 'The password could not be changed.')),
          );
        },
      });
  }
}
