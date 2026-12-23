import { Location } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  afterNextRender,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import {
  NonNullableFormBuilder,
  ReactiveFormsModule,
  ValidatorFn,
  Validators,
} from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { finalize, startWith } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { applyServerErrors } from '../core/api/apply-server-errors';
import { AuthService } from '../core/auth/auth.service';
import { visibleError } from '../core/forms/error-text';
import { passwordChecklist, passwordRule } from '../core/forms/password-rule';
import { Notifier } from '../core/ui/notifier';
import { Field } from '../shared/ui/field';
import { Icon } from '../shared/ui/icon';
import { ThemeToggle } from '../shared/ui/theme-toggle';

const NOT_COMPLETE = 'This link is not complete. Ask for a new one.';

/**
 * The token of a reset link, from the part of the address after the #. A real one is 43 letters, digits, "-" and "_"; anything
 * else is not looked up.
 */
export function resetTokenFrom(fragment: string | null | undefined): string | null {
  const token = new URLSearchParams(fragment ?? '').get('token')?.trim() ?? '';
  return /^[A-Za-z0-9_-]{1,128}$/.test(token) ? token : null;
}

/**
 * Where the link in the reset email lands. The token is in the address after the #, which the browser never sends to a server;
 * it is read once and taken out of the address bar, so it is not left on the screen or in the history.
 */
@Component({
  selector: 'app-reset-password-page',
  imports: [Field, Icon, ReactiveFormsModule, RouterLink, ThemeToggle],
  template: `
    <div
      class="relative flex min-h-screen items-center justify-center bg-surface p-gutter-lg"
      data-testid="reset-password-page"
    >
      <app-theme-toggle class="absolute right-gutter-lg top-gutter-lg" />
      <div class="animate-enter flex w-full max-w-md flex-col gap-gutter-lg">
        <div class="flex items-center justify-center gap-gutter-sm">
          <span class="flex h-9 w-9 items-center justify-center rounded-sm bg-primary">
            <app-icon name="support_agent" [size]="20" class="text-on-primary" />
          </span>
          <span class="font-title text-title-lg text-on-surface">HelpDesk IT Support</span>
        </div>

        <article
          class="card flex flex-col gap-gutter-lg p-gutter-xl"
          data-testid="reset-password-card"
        >
          @if (linkProblem(); as problem) {
            <header class="flex flex-col gap-gutter-xs" data-testid="reset-password-link-problem">
              <span class="flex items-center gap-gutter-sm text-error">
                <app-icon name="warning" [size]="22" />
                <h1
                  class="font-headline text-headline-lg text-on-surface"
                  data-testid="reset-password-title-text"
                >
                  This link cannot be used
                </h1>
              </span>
              <p
                class="font-body text-body-md text-on-surface-variant"
                data-testid="reset-password-link-problem-text"
              >
                {{ problem }}
              </p>
            </header>

            <div class="flex flex-wrap justify-end gap-gutter-sm">
              <a routerLink="/login" class="btn-ghost" data-testid="reset-password-back-link"
                >Back to sign in</a
              >
              <a
                routerLink="/forgot-password"
                class="btn-primary"
                data-testid="reset-password-new-link-btn"
              >
                <app-icon name="mail" [size]="18" />
                Ask for a new link
              </a>
            </div>
          } @else {
            <header class="flex flex-col gap-gutter-xs">
              <h1
                class="font-headline text-headline-lg text-on-surface"
                data-testid="reset-password-title-text"
              >
                Choose a new password
              </h1>
              <p
                class="font-body text-body-md text-on-surface-variant"
                data-testid="reset-password-intro-text"
              >
                It replaces your old one and signs you out everywhere else. You will sign in with it
                afterwards.
              </p>
            </header>

            @if (formError(); as message) {
              <div
                role="alert"
                class="flex items-start gap-gutter-sm rounded-md border border-error/30 bg-error-container p-gutter-md text-on-error-container"
              >
                <app-icon name="error" [size]="20" />
                <p class="font-body text-body-md" data-testid="reset-password-error-text">
                  {{ message }}
                </p>
              </div>
            }

            <form
              class="flex flex-col gap-gutter-md"
              [formGroup]="form"
              (ngSubmit)="submit()"
              novalidate
              data-testid="reset-password-form"
            >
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
                    data-testid="reset-password-new-input"
                  />
                  <button
                    type="button"
                    class="btn-ghost shrink-0"
                    (click)="showPassword.set(!showPassword())"
                    [attr.aria-label]="showPassword() ? 'Hide passwords' : 'Show passwords'"
                    [attr.aria-pressed]="showPassword()"
                    data-testid="reset-password-toggle-btn"
                  >
                    <app-icon
                      [name]="showPassword() ? 'visibility_off' : 'visibility'"
                      [size]="20"
                    />
                  </button>
                </div>
              </app-field>

              <ul
                class="grid grid-cols-1 gap-x-gutter-md gap-y-1 sm:grid-cols-2"
                aria-label="Password rule"
                data-testid="reset-password-rule"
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
                  data-testid="reset-password-confirm-input"
                />
              </app-field>

              <button
                type="submit"
                class="btn-primary w-full py-2.5"
                [disabled]="saving()"
                data-testid="reset-password-submit-btn"
              >
                <app-icon name="key" [size]="18" />
                {{ saving() ? 'Saving…' : 'Set password' }}
              </button>
            </form>
          }
        </article>
      </div>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ResetPasswordPage {
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly notifier = inject(Notifier);
  private readonly location = inject(Location);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  private readonly token = resetTokenFrom(inject(ActivatedRoute).snapshot.fragment);

  protected readonly visibleError = visibleError;
  protected readonly saving = signal(false);
  protected readonly formError = signal<string | null>(null);
  protected readonly showPassword = signal(false);
  /** Why the link cannot be used (none, ran out, used already). While it is set, there is no form. */
  protected readonly linkProblem = signal<string | null>(this.token ? null : NOT_COMPLETE);

  private readonly sameAsNew: ValidatorFn = (control) =>
    control.value && control.value !== this.form.controls.newPassword.value
      ? { password: 'The two passwords do not match.' }
      : null;

  protected readonly form = this.formBuilder.group({
    newPassword: ['', [Validators.required, passwordRule]],
    confirmPassword: ['', [Validators.required, this.sameAsNew]],
  });

  private readonly newPasswordText = toSignal(
    this.form.controls.newPassword.valueChanges.pipe(startWith('')),
    { initialValue: '' },
  );
  protected readonly checklist = computed(() => passwordChecklist(this.newPasswordText()));

  constructor() {
    if (this.token) {
      // Now that the page has it, the token has no business in the address bar or in the history.
      this.location.replaceState('/reset-password');
    }

    this.form.controls.newPassword.valueChanges
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.form.controls.confirmPassword.updateValueAndValidity());
    afterNextRender(() => this.host.nativeElement.querySelector('input')?.focus());
  }

  protected submit(): void {
    if (!this.token) {
      return;
    }

    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.saving.set(true);
    this.formError.set(null);

    this.auth
      .resetPassword(this.token, this.form.controls.newPassword.value)
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe({
        next: () => {
          this.notifier.success('Your password was changed. Sign in with it.');
          void this.router.navigateByUrl('/login');
        },
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          const linkError = problem.errors?.['token']?.[0];
          if (linkError) {
            this.linkProblem.set(linkError);
            return;
          }

          const unmatched = applyServerErrors(this.form, problem);
          this.formError.set(
            unmatched[0] ??
              (problem.errors ? null : (problem.detail ?? 'The password could not be changed.')),
          );
        },
      });
  }
}
