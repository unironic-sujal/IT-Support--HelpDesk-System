import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { PageHeader } from '../shared/ui/page-header';

const TAB =
  'rounded px-gutter-lg py-gutter-xs font-label text-label-lg text-on-surface-variant transition-colors hover:text-on-surface';

/**
 * The top of the Operations Dashboard: the title, the action of the open tab (projected) and the two tabs, Right now and Trends.
 * Each tab is its own route, so a link or a refresh lands on the right one, like the tabs of System Management.
 */
@Component({
  selector: 'app-dashboard-header',
  imports: [PageHeader, RouterLink, RouterLinkActive],
  template: `
    <div class="flex flex-col gap-gutter-lg">
      <app-page-header
        heading="Operations Dashboard"
        [subheading]="subheading()"
        titleTestId="dashboard-title-text"
      >
        <ng-content />
      </app-page-header>

      <nav
        class="inline-flex w-fit rounded-md border border-outline-variant bg-surface-container-low p-1"
        aria-label="Dashboard sections"
      >
        <a
          routerLink="/dashboard"
          [routerLinkActiveOptions]="{ exact: true }"
          routerLinkActive="bg-surface-container-lowest text-primary"
          #liveTab="routerLinkActive"
          [attr.aria-current]="liveTab.isActive ? 'page' : null"
          [class]="tab"
          data-testid="dashboard-tab-live-link"
        >
          Right now
        </a>
        <a
          routerLink="/dashboard/trends"
          routerLinkActive="bg-surface-container-lowest text-primary"
          #trendsTab="routerLinkActive"
          [attr.aria-current]="trendsTab.isActive ? 'page' : null"
          [class]="tab"
          data-testid="dashboard-tab-trends-link"
        >
          Trends
        </a>
      </nav>
    </div>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardHeader {
  readonly subheading = input.required<string>();

  protected readonly tab = TAB;
}
