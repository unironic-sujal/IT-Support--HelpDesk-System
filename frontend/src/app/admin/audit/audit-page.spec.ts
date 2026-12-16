import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { AuditFilters, AuditLogEntry, auditActionLabel, auditTarget, hasAuditFilters, DEFAULT_AUDIT_FILTERS } from '../../core/api/audit.models';
import { AuditService } from '../../core/api/audit.service';
import { ManagementCounts } from '../../core/api/management-counts';
import { PagedResult } from '../../core/api/requests.models';
import { Notifier } from '../../core/ui/notifier';
import { AuditPage } from './audit-page';

const entry = (over: Partial<AuditLogEntry>): AuditLogEntry => ({
  id: 1,
  action: 'PasswordSet',
  area: 'Users',
  actorName: 'Asha Admin',
  targetName: 'Priya Requester',
  subject: null,
  detail: 'A temporary password was set for Priya Requester.',
  createdAt: '2026-12-01T09:30:00Z',
  ...over,
});

const lines: AuditLogEntry[] = [
  entry({ id: 3, action: 'SubCategoryCreated', area: 'Catalog', targetName: null, subject: 'SubCategory', detail: 'Hardware: created.' }),
  entry({ id: 2, action: 'CategoryUpdated', area: 'Catalog', actorName: null, targetName: null, subject: 'Category', detail: null }),
  entry({ id: 1 }),
];

const page = (items: AuditLogEntry[]): PagedResult<AuditLogEntry> => ({ items, page: 1, pageSize: 25, totalCount: items.length });

function setup(overrides: Partial<Record<keyof AuditService, unknown>> = {}, items: AuditLogEntry[] = lines) {
  const base = {
    list: vi.fn<(filters: AuditFilters) => unknown>(() => of(page(items))),
    exportCsv: vi.fn(() => of({ rows: 3, truncated: false })),
  };
  const service = { ...base, ...overrides } as typeof base;
  const notifier = { success: vi.fn(), error: vi.fn() };
  const counts = { userCount: signal<number | null>(8), subCategoryCount: signal<number | null>(9), ensureLoaded: vi.fn() };

  TestBed.configureTestingModule({
    imports: [AuditPage],
    providers: [
      provideRouter([]),
      { provide: AuditService, useValue: service },
      { provide: Notifier, useValue: notifier },
      { provide: ManagementCounts, useValue: counts },
    ],
  });

  const fixture = TestBed.createComponent(AuditPage);
  fixture.detectChanges();
  return { fixture, element: fixture.nativeElement as HTMLElement, service, notifier };
}

const find = (root: ParentNode, id: string) => root.querySelector<HTMLElement>(`[data-testid="${id}"]`);
const all = (root: ParentNode, id: string) => Array.from(root.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`));
const text = (root: ParentNode, id: string) => find(root, id)?.textContent?.replace(/\s+/g, ' ').trim();

async function settle(fixture: { detectChanges(): void; whenStable(): Promise<unknown> }) {
  await fixture.whenStable();
  fixture.detectChanges();
}

function type(input: HTMLInputElement | HTMLSelectElement, value: string, event = 'input') {
  input.value = value;
  input.dispatchEvent(new Event(event));
}

describe('AuditPage', () => {
  it('lists each change with plain words, who did it and to whom', async () => {
    const { fixture, element } = setup();
    await settle(fixture);

    expect(all(element, 'audit-row')).toHaveLength(3);
    expect(all(element, 'audit-action-text').map((item) => item.textContent)).toEqual(['Sub-category added', 'Category changed', 'Temporary password set']);
    expect(all(element, 'audit-actor-text').map((item) => item.textContent?.trim())).toEqual(['Asha Admin', 'The system', 'Asha Admin']);
    expect(all(element, 'audit-target-text').map((item) => item.textContent?.trim())).toEqual(['Sub-category', 'Category', 'Priya Requester']);
    expect(all(element, 'audit-area-text').map((item) => item.textContent)).toEqual(['Catalog', 'Catalog', 'Users']);
    expect(text(element, 'audit-detail-text')).toBe('Hardware: created.');
  });

  it('is the third tab of System Management', async () => {
    const { fixture, element } = setup();
    await settle(fixture);

    expect(find(element, 'system-tab-audit-link')?.getAttribute('href')).toBe('/admin/audit');
    expect(find(element, 'system-tab-audit-link')?.getAttribute('aria-current')).toBeNull();
  });

  it('asks the server for the chosen area, action and dates, and clears them again', async () => {
    const { fixture, element, service } = setup();
    await settle(fixture);

    type(find(element, 'audit-area-select') as HTMLSelectElement, 'catalog', 'change');
    fixture.detectChanges();
    expect(service.list).toHaveBeenLastCalledWith(expect.objectContaining({ area: 'catalog', page: 1 }));

    type(find(element, 'audit-action-select') as HTMLSelectElement, 'CategoryUpdated', 'change');
    type(find(element, 'audit-from-input') as HTMLInputElement, '2026-12-01', 'change');
    type(find(element, 'audit-to-input') as HTMLInputElement, '2026-12-05', 'change');
    fixture.detectChanges();
    expect(service.list).toHaveBeenLastCalledWith(expect.objectContaining({ area: 'catalog', action: 'CategoryUpdated', from: '2026-12-01', to: '2026-12-05' }));

    find(element, 'audit-clear-btn')!.click();
    fixture.detectChanges();
    expect(service.list).toHaveBeenLastCalledWith(expect.objectContaining({ area: '', action: '', from: '', to: '', search: '' }));
  });

  it('offers only the actions of the chosen area, and drops one that no longer fits', async () => {
    const { fixture, element } = setup();
    await settle(fixture);
    const options = () => Array.from((find(element, 'audit-action-select') as HTMLSelectElement).options).map((option) => option.value);

    expect(options()).toContain('PasswordSet');
    expect(options()).toContain('CategoryUpdated');

    type(find(element, 'audit-action-select') as HTMLSelectElement, 'PasswordSet', 'change');
    type(find(element, 'audit-area-select') as HTMLSelectElement, 'catalog', 'change');
    fixture.detectChanges();

    expect(options()).not.toContain('PasswordSet');
    expect(options()).toContain('SubCategoryDeleted');
  });

  it('says so when the end date is before the start date', async () => {
    const { fixture, element } = setup();
    await settle(fixture);

    type(find(element, 'audit-from-input') as HTMLInputElement, '2026-12-05', 'change');
    type(find(element, 'audit-to-input') as HTMLInputElement, '2026-12-01', 'change');
    fixture.detectChanges();

    expect(text(element, 'audit-range-error-text')).toBe('The end date must not be before the start date.');
  });

  it('waits for a pause in typing before it searches', async () => {
    vi.useFakeTimers();
    try {
      const { fixture, element, service } = setup();
      const calls = service.list.mock.calls.length;

      type(find(element, 'audit-search-input') as HTMLInputElement, 'Pri');
      await vi.advanceTimersByTimeAsync(100);
      type(find(element, 'audit-search-input') as HTMLInputElement, 'Priya');
      await vi.advanceTimersByTimeAsync(300);
      fixture.detectChanges();

      expect(service.list).toHaveBeenCalledTimes(calls + 1);
      expect(service.list).toHaveBeenLastCalledWith(expect.objectContaining({ search: 'Priya' }));
    } finally {
      vi.useRealTimers();
    }
  });

  it('does not bring back text that was typed just before the filters were cleared', async () => {
    vi.useFakeTimers();
    try {
      const { fixture, element, service } = setup();
      type(find(element, 'audit-area-select') as HTMLSelectElement, 'users', 'change');
      fixture.detectChanges();

      type(find(element, 'audit-search-input') as HTMLInputElement, 'Priya');
      find(element, 'audit-clear-btn')!.click();
      await vi.advanceTimersByTimeAsync(1000);
      fixture.detectChanges();

      expect(service.list).toHaveBeenLastCalledWith(expect.objectContaining({ area: '', search: '' }));
      expect(service.list.mock.calls.some(([filters]) => (filters as AuditFilters).search === 'Priya')).toBe(false);
    } finally {
      vi.useRealTimers();
    }
  });

  it('saves a CSV of the current filters and says how many lines it holds', async () => {
    const { fixture, element, service, notifier } = setup();
    await settle(fixture);
    type(find(element, 'audit-area-select') as HTMLSelectElement, 'users', 'change');
    fixture.detectChanges();

    find(element, 'audit-export-btn')!.click();
    await settle(fixture);

    expect(service.exportCsv).toHaveBeenCalledWith(expect.objectContaining({ area: 'users' }));
    expect(notifier.success).toHaveBeenCalledWith('Saved 3 lines.');
  });

  it('warns when more lines matched than the file can hold', async () => {
    const { fixture, element, notifier } = setup({ exportCsv: vi.fn(() => of({ rows: 5000, truncated: true })) });
    await settle(fixture);

    find(element, 'audit-export-btn')!.click();
    await settle(fixture);

    expect(notifier.success).toHaveBeenCalledWith(expect.stringContaining('More lines match'));
  });

  it('shows the reason when the export fails', async () => {
    const failure = new HttpErrorResponse({ status: 500, error: { status: 500, detail: 'Try again in a moment.' } });
    const { fixture, element, notifier } = setup({ exportCsv: vi.fn(() => throwError(() => failure)) });
    await settle(fixture);

    find(element, 'audit-export-btn')!.click();
    await settle(fixture);

    expect(notifier.error).toHaveBeenCalledWith('Try again in a moment.');
  });

  it('has nothing to export when nothing matches, and offers to clear the filters', async () => {
    const { fixture, element } = setup({}, []);
    await settle(fixture);

    expect((find(element, 'audit-export-btn') as HTMLButtonElement).disabled).toBe(true);
    expect(find(element, 'audit-empty-card')).not.toBeNull();
    expect(find(element, 'audit-empty-clear-btn')).toBeNull();

    type(find(element, 'audit-area-select') as HTMLSelectElement, 'users', 'change');
    fixture.detectChanges();

    expect(find(element, 'audit-empty-clear-btn')).not.toBeNull();
  });

  it('shows the API reason and retries when the log cannot be loaded', async () => {
    const failure = new HttpErrorResponse({ status: 500, error: { status: 500, detail: 'The database is busy.' } });
    const list = vi.fn().mockReturnValueOnce(throwError(() => failure)).mockReturnValue(of(page(lines)));
    const { fixture, element } = setup({ list });
    await settle(fixture);

    expect(find(element, 'audit-error')?.textContent).toContain('The database is busy.');

    (find(element, 'audit-error')!.querySelector('button') as HTMLButtonElement).click();
    await settle(fixture);

    expect(all(element, 'audit-row')).toHaveLength(3);
  });
});

describe('audit models', () => {
  it('words every action and shows an unknown code as it is', () => {
    expect(auditActionLabel('UserUnlocked')).toBe('Account unlocked');
    expect(auditActionLabel('SomethingNew')).toBe('SomethingNew');
  });

  it('names what a line was done to', () => {
    expect(auditTarget(entry({}))).toBe('Priya Requester');
    expect(auditTarget(entry({ targetName: null, subject: 'SubCategory' }))).toBe('Sub-category');
    expect(auditTarget(entry({ targetName: null, subject: 'Category' }))).toBe('Category');
    expect(auditTarget(entry({ targetName: null, subject: null }))).toBeNull();
  });

  it('knows when a filter is set', () => {
    expect(hasAuditFilters(DEFAULT_AUDIT_FILTERS)).toBe(false);
    expect(hasAuditFilters({ ...DEFAULT_AUDIT_FILTERS, search: '  ' })).toBe(false);
    expect(hasAuditFilters({ ...DEFAULT_AUDIT_FILTERS, from: '2026-12-01' })).toBe(true);
  });
});

describe('AuditPage and the URL', () => {
  it('opens already narrowed when the URL has an action', async () => {
    const params = convertToParamMap({ action: 'UserDeactivated', from: '2026-12-01' });
    TestBed.overrideProvider(ActivatedRoute, { useValue: { snapshot: { queryParamMap: params }, queryParamMap: of(params) } });
    const { fixture, element, service } = setup();
    await settle(fixture);

    expect(service.list).toHaveBeenCalledTimes(1);
    expect(service.list).toHaveBeenCalledWith(expect.objectContaining({ action: 'UserDeactivated', from: '2026-12-01', page: 1 }));
    expect(find(element, 'audit-clear-btn')).not.toBeNull();
  });

  it('follows a link to the page it is already on, such as one from the assistant', async () => {
    const { fixture, service } = setup();
    await settle(fixture);
    const calls = service.list.mock.calls.length;

    await TestBed.inject(Router).navigateByUrl('/?action=PasswordSet');
    await settle(fixture);

    expect(service.list).toHaveBeenCalledTimes(calls + 1);
    expect(service.list).toHaveBeenLastCalledWith(expect.objectContaining({ action: 'PasswordSet' }));
  });

  it('writes a chosen filter to the URL and does not load the log twice for it', async () => {
    const { fixture, element, service } = setup();
    await settle(fixture);
    const calls = service.list.mock.calls.length;

    type(find(element, 'audit-action-select') as HTMLSelectElement, 'PasswordSet', 'change');
    await settle(fixture);

    expect(TestBed.inject(Router).url).toBe('/?action=PasswordSet');
    expect(service.list).toHaveBeenCalledTimes(calls + 1);
  });
});
