import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from '../core/auth/auth.service';
import { Avatar } from '../shared/ui/avatar';
import { Icon } from '../shared/ui/icon';
import { NAV_ITEMS } from './nav-items';

/** The signed-in portal: top bar with the role's navigation and the user menu, then the page. */
@Component({
  selector: 'app-shell',
  imports: [Avatar, Icon, RouterLink, RouterLinkActive, RouterOutlet],
  templateUrl: './app-shell.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AppShell {
  private readonly auth = inject(AuthService);

  protected readonly user = this.auth.user;
  protected readonly items = computed(() => {
    const user = this.user();
    return user ? NAV_ITEMS[user.role] : [];
  });
  protected readonly subtitle = computed(() => {
    const user = this.user();
    return user ? [user.role, user.department].filter(Boolean).join(' · ') : '';
  });

  protected logout(): void {
    this.auth.logout();
  }
}
