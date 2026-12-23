import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  afterNextRender,
  inject,
  signal,
} from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { applyServerErrors } from '../core/api/apply-server-errors';
import { AuthService } from '../core/auth/auth.service';
import { visibleError } from '../core/forms/error-text';
import { Field } from '../shared/ui/field';
import { Icon } from '../shared/ui/icon';
import { ThemeToggle } from '../shared/ui/theme-toggle';

/**
 * Someone who cannot sign in asks for a link to choose a new password. The answer is the same whether or not the address has an
 * account, so the page says "if" and never "we found you": it cannot be used to find out who has an account.
 */
@Component({
  selector: 'app-forgot-password-page',
  imports: [Field, Icon, ReactiveFormsModule, RouterLink, ThemeToggle],
  template: `
    <div
      class="relative flex min-h-screen items-center justify-center bg-surface p-gutter-lg"
      data-testid="forgot-password-page"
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
          data-testid="forgot-password-card"
        >
          @if (sentTo(); as address) {
            <header class="flex flex-col gap-gutter-xs">
              <span class="flex items-center gap-gutter-sm text-success">
                <app-icon name="check_circle" [size]="22" />
                <h1
                  class="font-headline text-headline-lg text-on-surface"
                  data-testid="forgot-password-title-text"
                >
                  Check your email
                </h1>
              </span>
              <p
                class="font-body text-body-md text-on-surface-variant"
                data-testid="forgot-password-sent-text"
              >
                If an account uses <strong class="text-on-surface">{{ address }}</strong>, we have
                sent a link to choose a new password. It works once, for 30 minutes.
              </p>
              <p class="font-body text-body-sm text-on-surface-variant">
                Nothing yet? Look in your spam folder, and give it a minute or two before asking
                again. If you cannot reach that mailbox, ask an Admin to set a temporary password
                for you.
              </p>
            </header>

            <div class="flex flex-wrap justify-end gap-gutter-sm">
              <button
                type="button"
                class="btn-ghost"
                (click)="sentTo.set(null)"
                data-testid="forgot-password-again-btn"
              >
                Use another address
              </button>
              <a routerLink="/login" class="btn-primary" data-testid="forgot-password-back-link">
                <app-icon name="arrow_back" [size]="18" />
                Back to sign in
              </a>
            </div>
          } @else {
            <header class="flex flex-col gap-gutter-xs">
              <h1
                class="font-headline text-headline-lg text-on-surface"
                data-testid="forgot-password-title-text"
              >
                Forgot your password?
              </h1>
              <p
                class="font-body text-body-md text-on-surface-variant"
                data-testid="forgot-password-intro-text"
              >
                Enter your work email. If an account uses it, we will send a link to choose a new
                password.
              </p>
            </header>

            @if (formError(); as message) {
              <div
                role="alert"
                class="flex items-start gap-gutter-sm rounded-sm border border-error/30 bg-error-container px-gutter-md py-gutter-sm"
              >
                <app-icon name="error" [size]="18" class="mt-0.5 text-on-error-container" />
                <span
                  class="font-body text-body-sm text-on-error-container"
                  data-testid="forgot-password-error-text"
                  >{{ message }}</span
                >
              </div>
            }

            <form
              [formGroup]="form"
              (ngSubmit)="submit()"
              novalidate
              class="flex flex-col gap-gutter-md"
              data-testid="forgot-password-form"
            >
              <app-field label="Work email" [error]="visibleError(form.controls.email, 'Email')">
                <div class="relative flex items-center">
                  <app-icon
                    name="mail"
                    [size]="18"
                    class="pointer-events-none absolute left-3 text-on-surface-variant"
                  />
                  <input
                    class="field-control pl-10"
                    type="email"
                    formControlName="email"
                    autocomplete="username"
                    inputmode="email"
                    placeholder="name@helpdesk.local"
                    data-testid="forgot-password-email-input"
                  />
                </div>
              </app-field>

              <button
                type="submit"
                class="btn-primary w-full py-2.5"
                [disabled]="submitting()"
                data-testid="forgot-password-submit-btn"
              >
                {{ submitting() ? 'Sending…' : 'Send reset link' }}
              </button>
            </form>

            <footer class="border-t border-outline-variant pt-gutter-md">
              <a
                routerLink="/login"
                class="inline-flex items-center gap-gutter-xs font-label text-label-md text-primary hover:underline"
                data-testid="forgot-password-back-link"
              >
                <app-icon name="arrow_back" [size]="16" />
                Back to sign in
              </a>
            </footer>
          }
        </article>
      </div>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ForgotPasswordPage {
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly auth = inject(AuthService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  protected readonly visibleError = visibleError;
  protected readonly form = this.formBuilder.group({
    email: ['', [Validators.required, Validators.email, Validators.maxLength(256)]],
  });
  protected readonly submitting = signal(false);
  protected readonly formError = signal<string | null>(null);
  /** The address the link was asked for, shown on the confirmation so a typing mistake can be seen. Null until then. */
  protected readonly sentTo = signal<string | null>(null);

  constructor() {
    afterNextRender(() => this.host.nativeElement.querySelector('input')?.focus());
  }

  protected submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const email = this.form.controls.email.value.trim();
    this.submitting.set(true);
    this.formError.set(null);

    this.auth
      .requestPasswordReset(email)
      .pipe(finalize(() => this.submitting.set(false)))
      .subscribe({
        next: () => this.sentTo.set(email),
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          const unmatched = applyServerErrors(this.form, problem);
          this.formError.set(
            unmatched[0] ??
              (problem.errors ? null : (problem.detail ?? 'The link could not be requested.')),
          );
        },
      });
  }
}
