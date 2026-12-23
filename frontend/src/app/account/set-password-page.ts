import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { AuthUser } from '../core/auth/auth.models';
import { AuthService } from '../core/auth/auth.service';
import { safeReturnUrl } from '../core/auth/return-url';
import { Notifier } from '../core/ui/notifier';
import { Icon } from '../shared/ui/icon';
import { ThemeToggle } from '../shared/ui/theme-toggle';
import { PasswordChangeForm } from './password-change-form';

/**
 * The first thing a person sees when they sign in with a password an Admin chose. It cannot be skipped: the guards send
 * them back here from every other page, and the API refuses everything else. Signing out is the only other way out.
 */
@Component({
  selector: 'app-set-password-page',
  imports: [Icon, PasswordChangeForm, ThemeToggle],
  template: `
    <div
      class="relative flex min-h-screen items-center justify-center bg-surface p-gutter-lg"
      data-testid="set-password-page"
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
          data-testid="set-password-card"
        >
          <header class="flex flex-col gap-gutter-xs">
            <h1
              class="font-headline text-headline-lg text-on-surface"
              data-testid="set-password-title-text"
            >
              Set a new password
            </h1>
            <p
              class="font-body text-body-md text-on-surface-variant"
              data-testid="set-password-intro-text"
            >
              The password you signed in with was chosen for you by an Admin. Choose your own to
              continue. It replaces that one and is the one you use from now on.
            </p>
          </header>

          <app-password-change-form mode="first" (changed)="done($event)" />

          <footer
            class="flex items-center justify-between gap-gutter-sm border-t border-outline-variant pt-gutter-md"
          >
            <span
              class="min-w-0 truncate font-body text-body-sm text-on-surface-variant"
              [attr.title]="email()"
              >Signed in as {{ email() }}</span
            >
            <button
              type="button"
              class="btn-ghost shrink-0 whitespace-nowrap"
              (click)="signOut()"
              data-testid="set-password-signout-btn"
            >
              <app-icon name="logout" [size]="16" class="text-on-surface-variant" />
              Sign out
            </button>
          </footer>
        </article>
      </div>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SetPasswordPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly notifier = inject(Notifier);

  protected readonly email = () => this.auth.user()?.email ?? '';

  protected done(user: AuthUser): void {
    this.notifier.success('Your password is set.');
    void this.router.navigateByUrl(
      safeReturnUrl(this.route.snapshot.queryParamMap.get('returnUrl')) ??
        this.auth.landingPath(user.role),
    );
  }

  protected signOut(): void {
    this.auth.logout();
  }
}
