import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { catchError, finalize, map, of } from 'rxjs';
import { environment } from '../../environments/environment';
import { safeReturnUrl } from '../core/auth/return-url';
import { toApiProblem } from '../core/api/api-problem';
import { applyServerErrors } from '../core/api/apply-server-errors';
import { HealthService } from '../core/api/health.service';
import { AuthService } from '../core/auth/auth.service';
import { visibleError } from '../core/forms/error-text';
import { Field } from '../shared/ui/field';
import { Icon } from '../shared/ui/icon';
import { ThemeToggle } from '../shared/ui/theme-toggle';

interface DemoAccount {
  role: string;
  name: string;
  email: string;
  testId: string;
}

@Component({
  selector: 'app-login-page',
  imports: [Field, Icon, ReactiveFormsModule, RouterLink, ThemeToggle],
  templateUrl: './login-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LoginPage {
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  protected readonly visibleError = visibleError;
  protected readonly demoAccounts: DemoAccount[] = environment.showDemoAccounts
    ? [
        { role: 'Requester', name: 'Ravi', email: 'ravi.requester@helpdesk.local', testId: 'login-demo-requester-btn' },
        { role: 'Assignee', name: 'Sam', email: 'sam.assignee@helpdesk.local', testId: 'login-demo-assignee-btn' },
        { role: 'Admin', name: 'Asha', email: 'admin@helpdesk.local', testId: 'login-demo-admin-btn' },
      ]
    : [];

  protected readonly form = this.formBuilder.group({
    email: ['', [Validators.required, Validators.email, Validators.maxLength(256)]],
    password: ['', [Validators.required, Validators.maxLength(128)]],
  });
  protected readonly submitting = signal(false);
  protected readonly showPassword = signal(false);
  protected readonly formError = signal<string | null>(
    this.route.snapshot.queryParamMap.get('reason') === 'expired'
      ? 'Your session expired. Please sign in again.'
      : null,
  );
  /** The build number for the footer of the brand pane. Silent when the API cannot be reached. */
  protected readonly build = toSignal(
    inject(HealthService)
      .getSystemInfo()
      .pipe(
        map((info) => info.buildNumber),
        catchError(() => of(null)),
      ),
    { initialValue: null },
  );

  protected fill(email: string): void {
    this.form.controls.email.setValue(email);
    this.form.controls.email.markAsDirty();
    this.formError.set(null);
  }

  protected submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.submitting.set(true);
    this.formError.set(null);

    this.auth
      .login(this.form.getRawValue())
      .pipe(finalize(() => this.submitting.set(false)))
      .subscribe({
        next: (user) => {
          const returnUrl = safeReturnUrl(this.route.snapshot.queryParamMap.get('returnUrl'));
          if (user.mustChangePassword) {
            // A first or temporary password: choosing their own comes before anything else, then on to where they were going.
            void this.router.navigate(['/set-password'], { queryParams: returnUrl ? { returnUrl } : {} });
            return;
          }

          void this.router.navigateByUrl(returnUrl ?? this.auth.landingPath(user.role));
        },
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          const unmatched = applyServerErrors(this.form, problem);
          this.formError.set(unmatched[0] ?? problem.detail ?? 'Sign in failed.');
        },
      });
  }
}
