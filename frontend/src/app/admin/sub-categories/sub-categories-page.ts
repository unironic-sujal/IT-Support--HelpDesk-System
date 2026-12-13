import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { toApiProblem } from '../../core/api/api-problem';
import {
  AdminSubCategory,
  CatalogAuditEntry,
  CategoryRecord,
  DeleteSubCategoryResult,
  SubCategoryStatusFilter,
  fieldRuleSummary,
} from '../../core/api/catalog-admin.models';
import { CatalogAdminService } from '../../core/api/catalog-admin.service';
import { ManagementCounts } from '../../core/api/management-counts';
import { Notifier } from '../../core/ui/notifier';
import { Icon } from '../../shared/ui/icon';
import { EmptyState, ErrorState, TableSkeleton } from '../../shared/ui/state-panels';
import { SystemHeader } from '../system-header';
import { CategoryDialog } from './category-dialog';
import { SubCategoryDeleteDialog } from './sub-category-delete-dialog';
import { SubCategoryFormDialog } from './sub-category-form-dialog';

type DialogState =
  | { kind: 'form'; subCategory: AdminSubCategory | null }
  | { kind: 'category'; category: CategoryRecord }
  | { kind: 'delete'; subCategory: AdminSubCategory };

const ACTION_LABELS: Record<string, string> = {
  SubCategoryCreated: 'Sub-category added',
  SubCategoryUpdated: 'Sub-category changed',
  SubCategoryDeactivated: 'Sub-category deactivated',
  SubCategoryReactivated: 'Sub-category activated',
  SubCategoryDeleted: 'Sub-category deleted',
  CategoryUpdated: 'Category changed',
  CategoryDeactivated: 'Category deactivated',
  CategoryReactivated: 'Category activated',
};

/** Sub-category and category management (US-3.2, US-3.3): the rules behind the request form, kept as data. */
@Component({
  selector: 'app-sub-categories-page',
  imports: [
    CategoryDialog,
    DatePipe,
    EmptyState,
    ErrorState,
    Icon,
    SubCategoryDeleteDialog,
    SubCategoryFormDialog,
    SystemHeader,
    TableSkeleton,
  ],
  templateUrl: './sub-categories-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SubCategoriesPage {
  private readonly catalog = inject(CatalogAdminService);
  private readonly notifier = inject(Notifier);
  private readonly counts = inject(ManagementCounts);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly loading = signal(true);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly items = signal<AdminSubCategory[] | null>(null);
  protected readonly category = signal<CategoryRecord | null>(null);
  protected readonly audit = signal<CatalogAuditEntry[]>([]);
  protected readonly dialog = signal<DialogState | null>(null);
  protected readonly search = signal('');
  protected readonly status = signal<SubCategoryStatusFilter>('');
  protected readonly working = signal<number | null>(null);

  protected readonly filtered = computed(() => this.search().trim() !== '' || this.status() !== '');
  protected readonly visible = computed(() => {
    const term = this.search().trim().toLowerCase();
    const status = this.status();
    return (this.items() ?? []).filter(
      (item) =>
        (status === '' || (status === 'active') === item.isActive) &&
        (term === '' || item.name.toLowerCase().includes(term) || item.description.toLowerCase().includes(term)),
    );
  });
  protected readonly activeCount = computed(() => (this.items() ?? []).filter((item) => item.isActive).length);
  protected readonly inactiveCount = computed(() => (this.items() ?? []).filter((item) => !item.isActive).length);

  constructor() {
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.errorMessage.set(null);
    this.catalog
      .subCategories()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (items) => {
          this.items.set(items);
          this.counts.subCategoryCount.set(items.length);
          this.loading.set(false);
        },
        error: (error: unknown) => {
          this.items.set(null);
          this.errorMessage.set(toApiProblem(error).detail ?? 'The sub-categories could not be loaded.');
          this.loading.set(false);
        },
      });
    this.refreshSide();
  }

  protected onSearch(event: Event): void {
    this.search.set((event.target as HTMLInputElement).value);
  }

  protected setStatus(event: Event): void {
    this.status.set((event.target as HTMLSelectElement).value as SubCategoryStatusFilter);
  }

  protected clear(): void {
    this.search.set('');
    this.status.set('');
  }

  protected openCreate(): void {
    this.dialog.set({ kind: 'form', subCategory: null });
  }

  protected openEdit(subCategory: AdminSubCategory): void {
    this.dialog.set({ kind: 'form', subCategory });
  }

  protected openCategory(): void {
    const category = this.category();
    if (category) {
      this.dialog.set({ kind: 'category', category });
    }
  }

  protected openDelete(subCategory: AdminSubCategory): void {
    this.dialog.set({ kind: 'delete', subCategory });
  }

  protected closeDialog(): void {
    this.dialog.set(null);
  }

  protected onSaved(saved: AdminSubCategory, created: boolean): void {
    this.dialog.set(null);
    this.notifier.success(
      created ? `${saved.name} was added. Link Assignees to it in Assignee Routing so requests reach them.` : `${saved.name} was saved.`,
    );
    this.load();
  }

  protected onCategorySaved(): void {
    this.dialog.set(null);
    this.notifier.success('The category was saved.');
    this.refreshSide();
  }

  protected onRemoved(result: DeleteSubCategoryResult, name: string): void {
    this.dialog.set(null);
    this.notifier.success(result.outcome === 'Deleted' ? `${name} was deleted.` : `${name} is used by requests, so it was deactivated instead.`);
    this.load();
  }

  /** Switches a sub-category on or off without opening the form. */
  protected toggleActive(item: AdminSubCategory): void {
    this.working.set(item.id);
    this.catalog
      .update(item.id, {
        name: item.name,
        description: item.description,
        defaultPriority: item.defaultPriority,
        minimumPriority: item.minimumPriority,
        requiresApproval: item.requiresApproval,
        assetTagRule: item.assetTagRule,
        deviceTypeRule: item.deviceTypeRule,
        requiresTargetSystem: item.requiresTargetSystem,
        requiresVpnDetails: item.requiresVpnDetails,
        isOutage: item.isOutage,
        isActive: !item.isActive,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (saved) => {
          this.working.set(null);
          this.notifier.success(saved.isActive ? `${saved.name} is active again.` : `${saved.name} was deactivated.`);
          this.load();
        },
        error: (error: unknown) => {
          this.working.set(null);
          const problem = toApiProblem(error);
          this.notifier.error(problem.errors?.['isActive']?.[0] ?? problem.detail ?? 'The change could not be saved.');
        },
      });
  }

  protected priorityText(item: AdminSubCategory): string {
    return `${item.defaultPriority} / ${item.minimumPriority}${item.isOutage ? ' (Locked)' : ''}`;
  }

  protected rules(item: AdminSubCategory): string {
    return fieldRuleSummary(item);
  }

  protected actionLabel(entry: CatalogAuditEntry): string {
    return ACTION_LABELS[entry.action] ?? entry.action;
  }

  protected statusClass(active: boolean): string {
    const base = 'inline-flex items-center rounded-full px-2.5 py-0.5 font-label text-label-md whitespace-nowrap';
    return `${base} ${active ? 'bg-success-container text-on-success-container' : 'bg-surface-container-high text-on-surface-variant'}`;
  }

  /** The category card and the change log move with every save. */
  private refreshSide(): void {
    this.catalog.category().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: (value) => this.category.set(value), error: () => undefined });
    this.catalog.audit().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: (value) => this.audit.set(value), error: () => undefined });
  }
}
