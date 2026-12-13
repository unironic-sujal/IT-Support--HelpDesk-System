import { ChangeDetectionStrategy, Component, OnInit, inject, input } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { ManagementCounts } from '../core/api/management-counts';
import { PageHeader } from '../shared/ui/page-header';

/**
 * The top of System Management: the title, the main action of the open tab (projected), and the Users & Roles,
 * Sub-categories and Audit log tabs. Each tab is its own route, so a link or a refresh lands on the right one.
 */
@Component({
  selector: 'app-system-header',
  imports: [PageHeader, RouterLink, RouterLinkActive],
  template: `
    <div class="flex flex-col gap-gutter-lg">
      <app-page-header
        heading="System Management"
        subheading="Manage user accounts, single-role assignments, reporting managers, IT Support sub-category rules, and review the audit log."
        [titleTestId]="titleTestId()"
      >
        <ng-content />
      </app-page-header>

      <nav class="inline-flex w-fit rounded-md border border-outline-variant bg-surface-container-low p-1" aria-label="System management sections">
        <a
          routerLink="/admin/users"
          routerLinkActive="bg-surface-container-lowest text-primary"
          #usersTab="routerLinkActive"
          [attr.aria-current]="usersTab.isActive ? 'page' : null"
          class="rounded px-gutter-lg py-gutter-xs font-label text-label-lg text-on-surface-variant transition-colors hover:text-on-surface"
          data-testid="system-tab-users-link"
        >
          Users &amp; Roles@if (counts.userCount() !== null) {
            (<span class="tabular-nums" data-testid="system-tab-users-count-text">{{ counts.userCount() }}</span>)
          }
        </a>
        <a
          routerLink="/admin/sub-categories"
          routerLinkActive="bg-surface-container-lowest text-primary"
          #subCategoriesTab="routerLinkActive"
          [attr.aria-current]="subCategoriesTab.isActive ? 'page' : null"
          class="rounded px-gutter-lg py-gutter-xs font-label text-label-lg text-on-surface-variant transition-colors hover:text-on-surface"
          data-testid="system-tab-subcategories-link"
        >
          Sub-categories@if (counts.subCategoryCount() !== null) {
            (<span class="tabular-nums" data-testid="system-tab-subcategories-count-text">{{ counts.subCategoryCount() }}</span>)
          }
        </a>
        <a
          routerLink="/admin/audit"
          routerLinkActive="bg-surface-container-lowest text-primary"
          #auditTab="routerLinkActive"
          [attr.aria-current]="auditTab.isActive ? 'page' : null"
          class="rounded px-gutter-lg py-gutter-xs font-label text-label-lg text-on-surface-variant transition-colors hover:text-on-surface"
          data-testid="system-tab-audit-link"
        >
          Audit log
        </a>
      </nav>
    </div>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SystemHeader implements OnInit {
  protected readonly counts = inject(ManagementCounts);

  readonly titleTestId = input<string | null>(null);

  ngOnInit(): void {
    this.counts.ensureLoaded();
  }
}
