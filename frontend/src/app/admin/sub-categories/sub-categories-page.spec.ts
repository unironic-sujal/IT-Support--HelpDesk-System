import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { signal } from '@angular/core';
import { of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { AdminSubCategory, CategoryRecord } from '../../core/api/catalog-admin.models';
import { Notifier } from '../../core/ui/notifier';
import { CatalogAdminService } from '../../core/api/catalog-admin.service';
import { ManagementCounts } from '../../core/api/management-counts';
import { SubCategoriesPage } from './sub-categories-page';

const sub = (over: Partial<AdminSubCategory>): AdminSubCategory => ({
  id: 1,
  name: 'Hardware',
  description: 'Faults with laptops and other devices.',
  defaultPriority: 'Medium',
  minimumPriority: 'Low',
  slaTargetMinutes: 1440,
  requiresApproval: false,
  assetTagRule: 'Required',
  deviceTypeRule: 'Required',
  requiresTargetSystem: false,
  requiresVpnDetails: false,
  isOutage: false,
  isActive: true,
  sortOrder: 1,
  requestCount: 3,
  openRequestCount: 1,
  ...over,
});

const category: CategoryRecord = {
  id: 1,
  name: 'IT Support',
  description: 'IT support requests.',
  isActive: true,
  subCategoryCount: 4,
  activeSubCategoryCount: 3,
  updatedAt: null,
};

const catalogue: AdminSubCategory[] = [
  sub({}),
  sub({ id: 4, name: 'Server / Network Outage', defaultPriority: 'High', minimumPriority: 'High', assetTagRule: 'Hidden', deviceTypeRule: 'Hidden', isOutage: true, requestCount: 0, openRequestCount: 0 }),
  sub({ id: 7, name: 'VPN Access', requiresApproval: true, assetTagRule: 'Hidden', deviceTypeRule: 'Hidden', requiresVpnDetails: true }),
  sub({ id: 9, name: 'Printer & Peripherals', isActive: false, defaultPriority: 'Low' }),
];

function setup(overrides: Partial<Record<keyof CatalogAdminService, unknown>> = {}, items: AdminSubCategory[] = catalogue) {
  const base = {
    category: vi.fn(() => of(category)),
    updateCategory: vi.fn(() => of(category)),
    subCategories: vi.fn(() => of(items)),
    create: vi.fn((payload: unknown) => of(sub({ id: 20, name: (payload as { name: string }).name, requestCount: 0, openRequestCount: 0 }))),
    update: vi.fn((id: number, payload: unknown) => of(sub({ id, ...(payload as Partial<AdminSubCategory>) }))),
    remove: vi.fn(() => of({ outcome: 'Deleted', subCategory: null })),
    audit: vi.fn(() =>
      of([{ id: 1, action: 'SubCategoryCreated', actorName: 'Asha Admin', subject: 'SubCategory', detail: 'Hardware: created.', createdAt: '2026-12-13T09:00:00Z' }]),
    ),
  };
  const service = { ...base, ...overrides } as typeof base;
  const counts = { userCount: signal<number | null>(8), subCategoryCount: signal<number | null>(null), ensureLoaded: vi.fn() };

  TestBed.configureTestingModule({
    imports: [SubCategoriesPage],
    providers: [provideRouter([]), { provide: CatalogAdminService, useValue: service }, { provide: ManagementCounts, useValue: counts }],
  });

  const fixture = TestBed.createComponent(SubCategoriesPage);
  fixture.detectChanges();
  const notifier = TestBed.inject(Notifier);
  const toasts = () => notifier.toasts().map((toast) => toast.message);
  return { fixture, element: fixture.nativeElement as HTMLElement, service, counts, toasts };
}

const find = (root: ParentNode, id: string) => root.querySelector<HTMLElement>(`[data-testid="${id}"]`);
const all = (root: ParentNode, id: string) => Array.from(root.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`));
const text = (root: ParentNode, id: string) => find(root, id)?.textContent?.replace(/\s+/g, ' ').trim();

async function settle(fixture: { detectChanges(): void; whenStable(): Promise<unknown> }) {
  await fixture.whenStable();
  fixture.detectChanges();
}

function type(input: HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement, value: string, event = 'input') {
  input.value = value;
  input.dispatchEvent(new Event(event));
}

function check(input: HTMLElement, checked: boolean) {
  const box = input as HTMLInputElement;
  box.checked = checked;
  box.dispatchEvent(new Event('change'));
}

describe('SubCategoriesPage', () => {
  it('lists every sub-category, active or not, with priorities, approval, field rules and status', async () => {
    const { fixture, element, counts } = setup();
    await settle(fixture);

    expect(text(element, 'subcats-title-text')).toBe('System Management');
    expect(all(element, 'subcats-name-text').map((item) => item.textContent)).toEqual(['Hardware', 'Server / Network Outage', 'VPN Access', 'Printer & Peripherals']);
    expect(all(element, 'subcats-priority-text').map((item) => item.textContent)).toEqual(['Medium / Low', 'High / High (Locked)', 'Medium / Low', 'Low / Low']);
    expect(all(element, 'subcats-approval-text').map((item) => item.textContent)).toEqual(['No', 'No', 'Yes', 'No']);
    expect(all(element, 'subcats-rules-text').map((item) => item.textContent)).toEqual([
      'Asset tag (Req), Device type (Req)',
      'None',
      'VPN start, duration (1–3 mo), reason',
      'Asset tag (Req), Device type (Req)',
    ]);
    expect(all(element, 'subcats-status-text').map((item) => item.textContent)).toEqual(['Active', 'Active', 'Active', 'Inactive']);
    expect(all(element, 'subcats-usage-text')[0].textContent?.replace(/\s+/g, ' ').trim()).toBe('3 requests (1 open)');
    expect(counts.subCategoryCount()).toBe(4);
  });

  it('shows the category with its counts, and the recent changes', async () => {
    const { fixture, element } = setup();
    await settle(fixture);

    expect(text(element, 'subcats-category-name-text')).toBe('IT Support');
    expect(text(element, 'subcats-category-count-text')).toContain('3 of 4 sub-categories active');
    expect(all(element, 'subcats-audit-row')).toHaveLength(1);
    expect(text(element, 'subcats-audit-row')).toContain('Sub-category added by Asha Admin');
    expect(text(element, 'subcats-audit-row')).toContain('Hardware: created.');
  });

  it('filters by status and by search, and offers a way back', async () => {
    const { fixture, element } = setup();
    await settle(fixture);

    type(find(element, 'subcats-status-select') as HTMLSelectElement, 'inactive', 'change');
    fixture.detectChanges();
    expect(all(element, 'subcats-name-text').map((item) => item.textContent)).toEqual(['Printer & Peripherals']);

    type(find(element, 'subcats-status-select') as HTMLSelectElement, '', 'change');
    type(find(element, 'subcats-search-input') as HTMLInputElement, 'vpn');
    fixture.detectChanges();
    expect(all(element, 'subcats-name-text').map((item) => item.textContent)).toEqual(['VPN Access']);

    type(find(element, 'subcats-search-input') as HTMLInputElement, 'nothing like this');
    fixture.detectChanges();
    expect(find(element, 'subcats-empty-card')).not.toBeNull();

    find(element, 'subcats-empty-clear-btn')!.click();
    fixture.detectChanges();
    expect(all(element, 'subcats-row')).toHaveLength(4);
  });

  it('shows an error with a retry when the list cannot be loaded', async () => {
    const subCategories = vi.fn().mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 500, error: { status: 500, detail: 'Boom.' } }))).mockReturnValue(of(catalogue));
    const { fixture, element } = setup({ subCategories });
    await settle(fixture);

    expect(find(element, 'subcats-error')).not.toBeNull();
    expect(element.textContent).toContain('Boom.');

    (find(element, 'subcats-error')!.querySelector('button') as HTMLButtonElement).click();
    await settle(fixture);
    expect(all(element, 'subcats-row')).toHaveLength(4);
  });

  it('switches a sub-category off or on from the row, with the whole record', async () => {
    const { fixture, element, service } = setup();
    await settle(fixture);

    all(element, 'subcats-toggle-btn')[0].click();
    await settle(fixture);

    expect(service.update).toHaveBeenCalledWith(1, expect.objectContaining({ name: 'Hardware', isActive: false, defaultPriority: 'Medium', assetTagRule: 'Required' }));
    expect(all(element, 'subcats-toggle-btn')[3].textContent?.trim()).toBe('Activate');
  });

  it('says why when the row cannot be switched', async () => {
    const update = vi.fn(() => throwError(() => new HttpErrorResponse({ status: 409, error: { status: 409, detail: 'Conflict', errors: { isActive: ['IT Support is inactive. Activate the category before activating its sub-categories.'] } } })));
    const { fixture, element, toasts } = setup({ update });
    await settle(fixture);

    all(element, 'subcats-toggle-btn')[3].click();
    await settle(fixture);

    expect(update).toHaveBeenCalled();
    expect(toasts().join(' | ')).toContain('Activate the category before activating its sub-categories.');
  });

  describe('add dialog', () => {
    it('opens empty and does not send an empty form', async () => {
      const { fixture, element, service } = setup();
      await settle(fixture);

      find(element, 'subcats-create-btn')!.click();
      fixture.detectChanges();
      expect(text(element, 'subcat-form-title-text')).toBe('Add sub-category');
      expect(find(element, 'subcat-form-usage-text')).toBeNull();

      find(element, 'subcat-form-submit-btn')!.click();
      fixture.detectChanges();

      expect(service.create).not.toHaveBeenCalled();
      expect(element.textContent).toContain('Name is required.');
      expect(element.textContent).toContain('Description is required.');
    });

    it('refuses a default that is lower than the minimum, with a clear message, before it calls the server', async () => {
      const { fixture, element, service } = setup();
      await settle(fixture);
      find(element, 'subcats-create-btn')!.click();
      fixture.detectChanges();

      type(find(element, 'subcat-form-name-input') as HTMLInputElement, 'Licences');
      type(find(element, 'subcat-form-description-input') as HTMLTextAreaElement, 'Licence renewals.');
      type(find(element, 'subcat-form-default-select') as HTMLSelectElement, 'Low', 'change');
      type(find(element, 'subcat-form-minimum-select') as HTMLSelectElement, 'High', 'change');
      fixture.detectChanges();

      expect(element.textContent).toContain('The default priority (Low) is lower than the minimum priority (High).');
      find(element, 'subcat-form-submit-btn')!.click();
      fixture.detectChanges();
      expect(service.create).not.toHaveBeenCalled();
    });

    it('offers no Critical priority', async () => {
      const { fixture, element } = setup();
      await settle(fixture);
      find(element, 'subcats-create-btn')!.click();
      fixture.detectChanges();

      const options = Array.from((find(element, 'subcat-form-default-select') as HTMLSelectElement).options).map((option) => option.value);
      expect(options).toEqual(['High', 'Medium', 'Low']);
    });

    it('locks both priorities to High when the sub-category is an outage', async () => {
      const { fixture, element } = setup();
      await settle(fixture);
      find(element, 'subcats-create-btn')!.click();
      fixture.detectChanges();

      check(find(element, 'subcat-form-outage-checkbox')!, true);
      fixture.detectChanges();

      const defaultSelect = find(element, 'subcat-form-default-select') as HTMLSelectElement;
      const minimumSelect = find(element, 'subcat-form-minimum-select') as HTMLSelectElement;
      expect(defaultSelect.value).toBe('High');
      expect(minimumSelect.value).toBe('High');
      expect(defaultSelect.disabled).toBe(true);
      expect(minimumSelect.disabled).toBe(true);
    });

    it('adds the sub-category with trimmed values and reminds the Admin to link Assignees', async () => {
      const { fixture, element, service, toasts } = setup();
      await settle(fixture);
      find(element, 'subcats-create-btn')!.click();
      fixture.detectChanges();

      type(find(element, 'subcat-form-name-input') as HTMLInputElement, '  Licences  ');
      type(find(element, 'subcat-form-description-input') as HTMLTextAreaElement, ' Licence renewals. ');
      type(find(element, 'subcat-form-default-select') as HTMLSelectElement, 'High', 'change');
      check(find(element, 'subcat-form-approval-checkbox')!, true);
      type(find(element, 'subcat-form-assettag-select') as HTMLSelectElement, 'Optional', 'change');
      fixture.detectChanges();
      find(element, 'subcat-form-submit-btn')!.click();
      await settle(fixture);

      expect(service.create).toHaveBeenCalledWith({
        name: 'Licences',
        description: 'Licence renewals.',
        defaultPriority: 'High',
        minimumPriority: 'Low',
        requiresApproval: true,
        assetTagRule: 'Optional',
        deviceTypeRule: 'Hidden',
        requiresTargetSystem: false,
        requiresVpnDetails: false,
        isOutage: false,
        isActive: true,
      });
      expect(find(element, 'subcat-form-dialog')).toBeNull();
      expect(toasts().join(' | ')).toContain('Licences was added. Link Assignees to it in Assignee Routing');
    });

    it('puts a duplicate-name conflict under the name field and keeps the dialog open', async () => {
      const create = vi.fn(() => throwError(() => new HttpErrorResponse({ status: 409, error: { status: 409, detail: 'Conflict', errors: { name: ['Another sub-category already has this name.'] } } })));
      const { fixture, element } = setup({ create });
      await settle(fixture);
      find(element, 'subcats-create-btn')!.click();
      fixture.detectChanges();

      type(find(element, 'subcat-form-name-input') as HTMLInputElement, 'Hardware');
      type(find(element, 'subcat-form-description-input') as HTMLTextAreaElement, 'Anything.');
      fixture.detectChanges();
      find(element, 'subcat-form-submit-btn')!.click();
      await settle(fixture);

      expect(find(element, 'subcat-form-dialog')).not.toBeNull();
      expect(element.textContent).toContain('Another sub-category already has this name.');
      expect(find(element, 'subcat-form-error-text')).toBeNull();
    });

    it('closes without saving on Cancel', async () => {
      const { fixture, element, service } = setup();
      await settle(fixture);
      find(element, 'subcats-create-btn')!.click();
      fixture.detectChanges();

      find(element, 'subcat-form-cancel-btn')!.click();
      fixture.detectChanges();

      expect(find(element, 'subcat-form-dialog')).toBeNull();
      expect(service.create).not.toHaveBeenCalled();
    });
  });

  describe('edit dialog', () => {
    it('opens with the record filled in and says how many requests use it', async () => {
      const { fixture, element } = setup();
      await settle(fixture);

      all(element, 'subcats-edit-btn')[2].click();
      fixture.detectChanges();

      expect(text(element, 'subcat-form-title-text')).toBe('Edit sub-category');
      expect((find(element, 'subcat-form-name-input') as HTMLInputElement).value).toBe('VPN Access');
      expect((find(element, 'subcat-form-approval-checkbox') as HTMLInputElement).checked).toBe(true);
      expect((find(element, 'subcat-form-vpn-checkbox') as HTMLInputElement).checked).toBe(true);
      expect(text(element, 'subcat-form-usage-text')).toContain('Used by 3 requests (1 open).');
      expect(text(element, 'subcat-form-usage-text')).toContain('only applies to new requests');
    });

    it('saves a change with the whole record', async () => {
      const { fixture, element, service, toasts } = setup();
      await settle(fixture);
      all(element, 'subcats-edit-btn')[0].click();
      fixture.detectChanges();

      type(find(element, 'subcat-form-default-select') as HTMLSelectElement, 'High', 'change');
      fixture.detectChanges();
      find(element, 'subcat-form-submit-btn')!.click();
      await settle(fixture);

      expect(service.update).toHaveBeenCalledWith(1, expect.objectContaining({ name: 'Hardware', defaultPriority: 'High', minimumPriority: 'Low', isOutage: false }));
      expect(toasts().join(' | ')).toContain('Hardware was saved.');
    });

    it('keeps an outage at High and High', async () => {
      const { fixture, element, service } = setup();
      await settle(fixture);
      all(element, 'subcats-edit-btn')[1].click();
      fixture.detectChanges();

      expect((find(element, 'subcat-form-default-select') as HTMLSelectElement).disabled).toBe(true);
      find(element, 'subcat-form-submit-btn')!.click();
      await settle(fixture);

      expect(service.update).toHaveBeenCalledWith(4, expect.objectContaining({ defaultPriority: 'High', minimumPriority: 'High', isOutage: true }));
    });
  });

  describe('delete dialog', () => {
    it('says a used sub-category is deactivated instead, and does that', async () => {
      const remove = vi.fn(() => of({ outcome: 'Deactivated', subCategory: sub({ isActive: false }) }));
      const { fixture, element, toasts } = setup({ remove });
      await settle(fixture);

      all(element, 'subcats-delete-btn')[0].click();
      fixture.detectChanges();
      expect(text(element, 'subcat-delete-title-text')).toBe('Deactivate sub-category');
      expect(text(element, 'subcat-delete-message-text')).toContain('3 requests use Hardware, so it cannot be deleted.');
      expect(text(element, 'subcat-delete-confirm-btn')).toContain('Deactivate');

      find(element, 'subcat-delete-confirm-btn')!.click();
      await settle(fixture);

      expect(remove).toHaveBeenCalledWith(1);
      expect(find(element, 'subcat-delete-dialog')).toBeNull();
      expect(toasts().join(' | ')).toContain('Hardware is used by requests, so it was deactivated instead.');
    });

    it('deletes one nobody used, after asking', async () => {
      const { fixture, element, service, toasts } = setup();
      await settle(fixture);

      all(element, 'subcats-delete-btn')[1].click();
      fixture.detectChanges();
      expect(text(element, 'subcat-delete-title-text')).toBe('Delete sub-category');
      expect(text(element, 'subcat-delete-message-text')).toContain('will be deleted for good');

      find(element, 'subcat-delete-confirm-btn')!.click();
      await settle(fixture);

      expect(service.remove).toHaveBeenCalledWith(4);
      expect(toasts().join(' | ')).toContain('Server / Network Outage was deleted.');
    });

    it('does nothing on Cancel', async () => {
      const { fixture, element, service } = setup();
      await settle(fixture);

      all(element, 'subcats-delete-btn')[1].click();
      fixture.detectChanges();
      find(element, 'subcat-delete-cancel-btn')!.click();
      fixture.detectChanges();

      expect(find(element, 'subcat-delete-dialog')).toBeNull();
      expect(service.remove).not.toHaveBeenCalled();
    });
  });

  describe('category dialog', () => {
    it('opens with the category and saves a new name and description', async () => {
      const { fixture, element, service, toasts } = setup();
      await settle(fixture);

      find(element, 'subcats-category-edit-btn')!.click();
      fixture.detectChanges();
      expect((find(element, 'category-form-name-input') as HTMLInputElement).value).toBe('IT Support');

      type(find(element, 'category-form-name-input') as HTMLInputElement, '  IT Services ');
      type(find(element, 'category-form-description-input') as HTMLTextAreaElement, 'Everything IT.');
      fixture.detectChanges();
      find(element, 'category-form-submit-btn')!.click();
      await settle(fixture);

      expect(service.updateCategory).toHaveBeenCalledWith({ name: 'IT Services', description: 'Everything IT.', isActive: true });
      expect(find(element, 'category-form-dialog')).toBeNull();
      expect(toasts().join(' | ')).toContain('The category was saved.');
    });

    it('shows the refusal under the Active box when sub-categories are still active', async () => {
      const updateCategory = vi.fn(() =>
        throwError(() => new HttpErrorResponse({ status: 409, error: { status: 409, detail: 'Conflict', errors: { isActive: ['IT Support still has 3 active sub-categories. Deactivate them first, then deactivate the category.'] } } })),
      );
      const { fixture, element } = setup({ updateCategory });
      await settle(fixture);
      find(element, 'subcats-category-edit-btn')!.click();
      fixture.detectChanges();

      check(find(element, 'category-form-active-checkbox')!, false);
      fixture.detectChanges();
      find(element, 'category-form-submit-btn')!.click();
      await settle(fixture);

      expect(text(element, 'category-form-active-error-text')).toContain('still has 3 active sub-categories');
      expect(find(element, 'category-form-dialog')).not.toBeNull();
    });

    it('does not send a blank name', async () => {
      const { fixture, element, service } = setup();
      await settle(fixture);
      find(element, 'subcats-category-edit-btn')!.click();
      fixture.detectChanges();

      type(find(element, 'category-form-name-input') as HTMLInputElement, '   ');
      fixture.detectChanges();
      find(element, 'category-form-submit-btn')!.click();
      fixture.detectChanges();

      expect(service.updateCategory).not.toHaveBeenCalled();
    });
  });
});
