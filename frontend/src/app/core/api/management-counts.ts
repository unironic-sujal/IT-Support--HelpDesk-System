import { Injectable, inject, signal } from '@angular/core';
import { CatalogAdminService } from './catalog-admin.service';
import { UsersService } from './users.service';

/**
 * The two numbers on the System Management tabs, "Users & Roles (8)" and "Sub-categories (9)". Each screen sets its
 * own number after it loads or saves, and the other one is fetched once the first time the tabs show.
 */
@Injectable({ providedIn: 'root' })
export class ManagementCounts {
  private readonly users = inject(UsersService);
  private readonly catalog = inject(CatalogAdminService);

  readonly userCount = signal<number | null>(null);
  readonly subCategoryCount = signal<number | null>(null);

  /** Fills in whichever number is still unknown. A failure leaves the tab without a number. */
  ensureLoaded(): void {
    if (this.userCount() === null) {
      this.users.summary().subscribe({ next: (summary) => this.userCount.set(summary.total), error: () => undefined });
    }
    if (this.subCategoryCount() === null) {
      this.catalog.subCategories().subscribe({ next: (items) => this.subCategoryCount.set(items.length), error: () => undefined });
    }
  }
}
