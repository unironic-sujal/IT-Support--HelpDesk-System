import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter } from 'rxjs';
import { ChangePasswordDialog } from '../account/change-password-dialog';
import { ApprovalsService } from '../core/api/approvals.service';
import { AuthService } from '../core/auth/auth.service';
import { Avatar } from '../shared/ui/avatar';
import { Icon } from '../shared/ui/icon';
import { ThemeToggle } from '../shared/ui/theme-toggle';
import { APPROVALS_NAV_ITEM, NAV_ITEMS, NavItem } from './nav-items';
import { AssistantWidget } from './assistant/assistant-widget';
import { NotificationBell } from './notification-bell';

/** The signed-in portal: top bar with the role's navigation and the user menu, then the page. */
@Component({
  selector: 'app-shell',
  imports: [AssistantWidget, Avatar, ChangePasswordDialog, Icon, NotificationBell, RouterLink, RouterLinkActive, RouterOutlet, ThemeToggle],
  templateUrl: './app-shell.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AppShell {
  private readonly auth = inject(AuthService);
  private readonly approvals = inject(ApprovalsService);
  private readonly router = inject(Router);

  protected readonly user = this.auth.user;
  protected readonly changingPassword = signal(false);
  protected readonly items = computed<NavItem[]>(() => {
    const user = this.user();
    if (!user) {
      return [];
    }

    const base = NAV_ITEMS[user.role];
    const summary = this.approvals.summary();
    if (!summary?.canApprove) {
      return base;
    }

    // A manager's first job is the decisions waiting for them. An Admin's is the dashboard, so it goes last.
    const approvals: NavItem = { ...APPROVALS_NAV_ITEM, badge: summary.pendingCount };
    return user.role === 'Admin' ? [...base, approvals] : [approvals, ...base];
  });
  /** An Admin who approves has five links. On a wide screen the title, the name and the labels show too, so the links move closer. */
  protected readonly crowded = computed(() => this.items().length > 4);
  protected readonly subtitle = computed(() => {
    const user = this.user();
    return user ? [user.role, user.department].filter(Boolean).join(' · ') : '';
  });

  constructor() {
    // Another person may have used this tab before: forget what the menu knew, then ask for this person.
    this.approvals.clear();
    this.approvals.refresh();
    this.router.events
      .pipe(filter((event) => event instanceof NavigationEnd), takeUntilDestroyed())
      .subscribe(() => this.approvals.refresh());
  }

  protected logout(): void {
    this.auth.logout();
  }
}
