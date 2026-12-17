import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { ManagementCounts } from '../../core/api/management-counts';
import { PagedResult } from '../../core/api/requests.models';
import { UserFilters, UserRecord } from '../../core/api/users.models';
import { UsersService } from '../../core/api/users.service';
import { AuthService } from '../../core/auth/auth.service';
import { UsersPage } from './users-page';

const user = (over: Partial<UserRecord>): UserRecord => ({
  id: 1,
  fullName: 'Ravi Requester',
  email: 'ravi.requester@helpdesk.local',
  role: 'Requester',
  department: 'Engineering',
  isActive: true,
  isAvailable: true,
  reportingManagerId: 2,
  reportingManagerName: 'Meera Manager',
  isLocked: false,
  lockoutEnd: null,
  failedAttempts: 0,
  maxFailedAttempts: 5,
  mustChangePassword: false,
  createdAt: '2026-12-01T09:00:00Z',
  ...over,
});

const everyone: UserRecord[] = [
  user({ id: 10, fullName: 'Asha Admin', email: 'admin@helpdesk.local', role: 'Admin', reportingManagerId: null, reportingManagerName: null }),
  user({ id: 1 }),
  user({ id: 3, fullName: 'Lock User', email: 'lock.user@helpdesk.local', isLocked: true, failedAttempts: 5 }),
  user({ id: 4, fullName: 'Old Hand', email: 'old.hand@helpdesk.local', isActive: false }),
];

const page = (items: UserRecord[]): PagedResult<UserRecord> => ({ items, page: 1, pageSize: 10, totalCount: items.length });

function setup(overrides: Partial<Record<keyof UsersService, unknown>> = {}, items: UserRecord[] = everyone) {
  const base = {
    list: vi.fn<(filters: UserFilters) => unknown>(() => of(page(items))),
    summary: vi.fn(() => of({ total: 4, active: 3, inactive: 1, locked: 1, admins: 1, assignees: 0, requesters: 3 })),
    options: vi.fn(() => of([{ id: 2, fullName: 'Meera Manager', email: 'meera@helpdesk.local', role: 'Requester' }])),
    create: vi.fn((payload: unknown) => of(user({ id: 50, fullName: (payload as { fullName: string }).fullName }))),
    update: vi.fn(() => of(user({}))),
    unlock: vi.fn(() => of(user({ id: 3 }))),
    setPassword: vi.fn(() => of(user({ id: 3 }))),
    audit: vi.fn(() => of([])),
  };
  const service = { ...base, ...overrides } as typeof base;
  const counts = { userCount: signal<number | null>(null), subCategoryCount: signal<number | null>(9), ensureLoaded: vi.fn() };

  TestBed.configureTestingModule({
    imports: [UsersPage],
    providers: [
      provideRouter([]),
      { provide: UsersService, useValue: service },
      { provide: ManagementCounts, useValue: counts },
      { provide: AuthService, useValue: { user: signal({ id: 10, email: 'admin@helpdesk.local', fullName: 'Asha Admin', role: 'Admin' }) } },
    ],
  });

  const fixture = TestBed.createComponent(UsersPage);
  fixture.detectChanges();
  return { fixture, element: fixture.nativeElement as HTMLElement, service, counts };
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

describe('UsersPage', () => {
  it('marks a person who still has the password an Admin chose, and nobody else', async () => {
    const { fixture, element } = setup({}, [
      user({ id: 1 }),
      user({ id: 2, fullName: 'New Hire', mustChangePassword: true }),
      user({ id: 3, fullName: 'Gone Hire', mustChangePassword: true, isActive: false }),
    ]);
    await settle(fixture);

    const rows = all(element, 'users-row');
    expect(rows[0].querySelector('[data-testid="users-must-change-text"]')).toBeNull();
    expect(rows[1].querySelector('[data-testid="users-must-change-text"]')?.textContent).toContain('Has not chosen a password yet');
    expect(rows[1].querySelector('[data-testid="users-status-text"]')?.textContent).toBe('Active');
    expect(rows[2].querySelector('[data-testid="users-must-change-text"]')).toBeNull();
  });

  it('lists each person with role, manager and account status, and the counts above', async () => {
    const { fixture, element } = setup();
    await settle(fixture);

    expect(all(element, 'users-row')).toHaveLength(4);
    expect(all(element, 'users-name-text').map((item) => item.textContent)).toEqual(['Asha Admin', 'Ravi Requester', 'Lock User', 'Old Hand']);
    expect(all(element, 'users-role-text')[0].textContent).toBe('Admin');
    expect(all(element, 'users-manager-text').map((item) => item.textContent)).toEqual(['None (an Admin approves)', 'Meera Manager', 'Meera Manager', 'Meera Manager']);
    expect(all(element, 'users-status-text').map((item) => item.textContent)).toEqual(['Active', 'Active', 'Locked (5/5 failed)', 'Inactive']);
    expect(text(element, 'users-total-text')).toBe('4');
    expect(text(element, 'users-locked-text')).toBe('1');
  });

  it('sits under the System Management title and its tabs, and tells the tabs how many users there are', async () => {
    const { fixture, element, counts } = setup();
    await settle(fixture);

    expect(text(element, 'users-title-text')).toBe('System Management');
    expect(find(element, 'system-tab-users-link')?.getAttribute('href')).toBe('/admin/users');
    expect(find(element, 'system-tab-subcategories-link')?.getAttribute('href')).toBe('/admin/sub-categories');
    expect(text(element, 'system-tab-subcategories-count-text')).toBe('9');
    expect(counts.userCount()).toBe(4);
    expect(counts.ensureLoaded).toHaveBeenCalled();
  });

  it('offers "Unlock & reset" only on a locked, active account', async () => {
    const { fixture, element } = setup();
    await settle(fixture);

    expect(all(element, 'users-unlock-btn')).toHaveLength(1);
    expect(all(element, 'users-row')[2].querySelector('[data-testid="users-unlock-btn"]')).not.toBeNull();
  });

  it('asks the server for the chosen role and status, and clears them again', async () => {
    const { fixture, element, service } = setup();
    await settle(fixture);

    type(find(element, 'users-role-select') as HTMLSelectElement, 'Assignee', 'change');
    fixture.detectChanges();
    expect(service.list).toHaveBeenLastCalledWith(expect.objectContaining({ role: 'Assignee', page: 1 }));

    type(find(element, 'users-status-select') as HTMLSelectElement, 'locked', 'change');
    fixture.detectChanges();
    expect(service.list).toHaveBeenLastCalledWith(expect.objectContaining({ role: 'Assignee', status: 'locked' }));

    find(element, 'users-clear-btn')!.click();
    fixture.detectChanges();
    expect(service.list).toHaveBeenLastCalledWith(expect.objectContaining({ role: '', status: '', search: '' }));
  });

  it('waits for a pause in typing before it searches', async () => {
    vi.useFakeTimers();
    try {
      const { fixture, element, service } = setup();
      const calls = service.list.mock.calls.length;

      type(find(element, 'users-search-input') as HTMLInputElement, 'meera');
      await vi.advanceTimersByTimeAsync(100);
      expect(service.list.mock.calls.length).toBe(calls);

      await vi.advanceTimersByTimeAsync(300);
      fixture.detectChanges();
      expect(service.list).toHaveBeenLastCalledWith(expect.objectContaining({ search: 'meera' }));
    } finally {
      vi.useRealTimers();
    }
  });

  it('shows an empty state with a way to clear when nothing matches', async () => {
    const { fixture, element } = setup({}, []);
    await settle(fixture);

    expect(find(element, 'users-empty-card')).not.toBeNull();
  });

  it('shows an error with a retry when the list cannot be loaded', async () => {
    const { fixture, element } = setup({ list: vi.fn(() => throwError(() => new HttpErrorResponse({ status: 500 }))) });
    await settle(fixture);

    expect(find(element, 'users-error')).not.toBeNull();
    expect(all(element, 'users-row')).toHaveLength(0);
  });

  describe('create dialog', () => {
    const open = async () => {
      const context = setup();
      await settle(context.fixture);
      find(context.element, 'users-create-btn')!.click();
      context.fixture.detectChanges();
      return context;
    };

    const fill = (element: HTMLElement, password = 'Test_Pass_1!') => {
      type(find(element, 'user-form-fullname-input') as HTMLInputElement, '  Tess New ');
      type(find(element, 'user-form-email-input') as HTMLInputElement, 'tess.new@helpdesk.local');
      type(find(element, 'user-form-role-select') as HTMLSelectElement, 'Assignee', 'change');
      type(find(element, 'user-form-department-input') as HTMLInputElement, 'Finance');
      type(find(element, 'user-form-password-input') as HTMLInputElement, password);
    };

    it('opens empty, with a password field and no activity list', async () => {
      const { element } = await open();

      expect(text(element, 'user-form-title-text')).toBe('Create user');
      expect(find(element, 'user-form-password-input')).not.toBeNull();
      expect(find(element, 'user-form-set-password-btn')).toBeNull();
    });

    it('does not send an empty or weak form and says what is wrong', async () => {
      const { fixture, element, service } = await open();

      find(element, 'user-form-submit-btn')!.click();
      fixture.detectChanges();
      expect(service.create).not.toHaveBeenCalled();
      expect(element.textContent).toContain('Full name is required.');
      expect(element.textContent).toContain('Email is required.');

      fill(element, 'weakpass');
      find(element, 'user-form-submit-btn')!.click();
      fixture.detectChanges();
      expect(service.create).not.toHaveBeenCalled();
      expect(element.textContent).toContain('Password needs an upper case letter.');
    });

    it('creates the user with trimmed values and tells the Admin to link an Assignee', async () => {
      const { fixture, element, service } = await open();
      fill(element);
      const manager = find(element, 'user-form-manager-select') as HTMLSelectElement;
      manager.selectedIndex = 1; // the first person after "No reporting manager"
      manager.dispatchEvent(new Event('change'));

      find(element, 'user-form-submit-btn')!.click();
      await settle(fixture);

      expect(service.create).toHaveBeenCalledWith({
        fullName: 'Tess New',
        email: 'tess.new@helpdesk.local',
        role: 'Assignee',
        department: 'Finance',
        reportingManagerId: 2,
        password: 'Test_Pass_1!',
        isActive: true,
      });
      expect(find(element, 'user-form-dialog')).toBeNull();
      expect(TestBed.inject(UsersService).list).toHaveBeenCalledTimes(2);
    });

    it('puts a duplicate-email conflict under the email field and keeps the dialog open', async () => {
      const conflict = new HttpErrorResponse({
        status: 409,
        error: { status: 409, title: 'Conflict', detail: 'Another user already has this email address.', errors: { email: ['Another user already has this email address.'] } },
      });
      const { fixture, element } = setup({ create: vi.fn(() => throwError(() => conflict)) });
      await settle(fixture);
      find(element, 'users-create-btn')!.click();
      fixture.detectChanges();
      fill(element);

      find(element, 'user-form-submit-btn')!.click();
      await settle(fixture);

      expect(find(element, 'user-form-dialog')).not.toBeNull();
      expect(element.textContent).toContain('Another user already has this email address.');
      expect(find(element, 'user-form-error-text')).toBeNull();
    });

    it('fills a password that meets the rule and shows it', async () => {
      const { fixture, element } = await open();

      find(element, 'user-form-generate-btn')!.click();
      fixture.detectChanges();

      const input = find(element, 'user-form-password-input') as HTMLInputElement;
      expect(input.type).toBe('text');
      expect(input.value).toHaveLength(14);
      expect(all(element, 'user-form-password-rule').flatMap((list) => Array.from(list.querySelectorAll('li.text-success')))).toHaveLength(5);
    });

    it('closes without saving on Cancel', async () => {
      const { fixture, element, service } = await open();

      find(element, 'user-form-cancel-btn')!.click();
      fixture.detectChanges();

      expect(find(element, 'user-form-dialog')).toBeNull();
      expect(service.create).not.toHaveBeenCalled();
    });
  });

  describe('edit dialog', () => {
    it('opens with the person filled in and their activity listed', async () => {
      const { fixture, element, service } = setup({
        audit: vi.fn(() => of([{ id: 1, action: 'UserCreated', actorName: 'Asha Admin', detail: 'Created as Requester.', createdAt: '2026-12-01T09:00:00Z' }])),
      });
      await settle(fixture);

      all(element, 'users-edit-btn')[1].click();
      await settle(fixture);

      expect(text(element, 'user-form-title-text')).toBe('Edit user');
      expect((find(element, 'user-form-fullname-input') as HTMLInputElement).value).toBe('Ravi Requester');
      expect((find(element, 'user-form-email-input') as HTMLInputElement).value).toBe('ravi.requester@helpdesk.local');
      expect(find(element, 'user-form-password-input')).toBeNull();
      expect(service.audit).toHaveBeenCalledWith(1);
      expect(text(element, 'user-form-audit-row')).toContain('Account created by Asha Admin');
    });

    it('saves a change with the whole record', async () => {
      const { fixture, element, service } = setup();
      await settle(fixture);
      all(element, 'users-edit-btn')[1].click();
      await settle(fixture);

      type(find(element, 'user-form-department-input') as HTMLInputElement, 'Sales');
      type(find(element, 'user-form-active-checkbox') as HTMLInputElement, '', 'click');
      find(element, 'user-form-submit-btn')!.click();
      await settle(fixture);

      expect(service.update).toHaveBeenCalledWith(1, expect.objectContaining({ department: 'Sales', role: 'Requester', reportingManagerId: 2 }));
    });

    it('does not let an Admin change their own role or deactivate themselves', async () => {
      const { fixture, element } = setup();
      await settle(fixture);

      all(element, 'users-edit-btn')[0].click();
      await settle(fixture);

      expect((find(element, 'user-form-role-select') as HTMLSelectElement).disabled).toBe(true);
      expect((find(element, 'user-form-active-checkbox') as HTMLInputElement).disabled).toBe(true);
    });

    it('shows a conflict such as "still has open requests" above the form', async () => {
      const conflict = new HttpErrorResponse({ status: 409, error: { status: 409, title: 'Conflict', detail: 'You cannot deactivate Ravi Requester yet: they still have 1 open request. Reassign them first.' } });
      const { fixture, element } = setup({ update: vi.fn(() => throwError(() => conflict)) });
      await settle(fixture);
      all(element, 'users-edit-btn')[1].click();
      await settle(fixture);

      find(element, 'user-form-submit-btn')!.click();
      await settle(fixture);

      expect(text(element, 'user-form-error-text')).toContain('still have 1 open request');
      expect(find(element, 'user-form-dialog')).not.toBeNull();
    });

    it('opens the password dialog from the edit dialog and returns to it on cancel', async () => {
      const { fixture, element } = setup();
      await settle(fixture);
      all(element, 'users-edit-btn')[1].click();
      await settle(fixture);

      find(element, 'user-form-set-password-btn')!.click();
      fixture.detectChanges();
      expect(find(element, 'user-password-dialog')).not.toBeNull();
      expect(text(element, 'user-password-title-text')).toBe('Set a temporary password');

      find(element, 'user-password-cancel-btn')!.click();
      fixture.detectChanges();
      expect(find(element, 'user-password-dialog')).toBeNull();
      expect(find(element, 'user-form-dialog')).not.toBeNull();
    });
  });

  describe('unlock dialog', () => {
    const open = async () => {
      const context = setup();
      await settle(context.fixture);
      find(context.element, 'users-unlock-btn')!.click();
      context.fixture.detectChanges();
      return context;
    };

    it('unlocks without touching the password when none is typed', async () => {
      const { fixture, element, service } = await open();

      expect(text(element, 'user-password-intro-text')).toContain('Lock User is locked after 5 failed sign-ins');
      expect(text(element, 'user-password-submit-btn')).toMatch(/Unlock$/);
      find(element, 'user-password-submit-btn')!.click();
      await settle(fixture);

      expect(service.unlock).toHaveBeenCalledWith(3);
      expect(service.setPassword).not.toHaveBeenCalled();
      expect(find(element, 'user-password-dialog')).toBeNull();
    });

    it('sets a new password, and unlocks, when one is typed', async () => {
      const { fixture, element, service } = await open();

      type(find(element, 'user-password-input') as HTMLInputElement, 'Temp_Pass_9#');
      fixture.detectChanges();
      expect(text(element, 'user-password-submit-btn')).toMatch(/Unlock and set password$/);
      find(element, 'user-password-submit-btn')!.click();
      await settle(fixture);

      expect(service.setPassword).toHaveBeenCalledWith(3, 'Temp_Pass_9#');
      expect(service.unlock).not.toHaveBeenCalled();
    });

    it('refuses a weak password before sending anything', async () => {
      const { fixture, element, service } = await open();

      type(find(element, 'user-password-input') as HTMLInputElement, 'weak');
      find(element, 'user-password-submit-btn')!.click();
      fixture.detectChanges();

      expect(service.setPassword).not.toHaveBeenCalled();
      expect(element.textContent).toContain('Password must be at least 8 characters.');
    });
  });
});

describe('UsersPage and the URL', () => {
  it('opens already narrowed when the URL has a role, a status or a search', async () => {
    TestBed.overrideProvider(ActivatedRoute, {
      useValue: { snapshot: { queryParamMap: convertToParamMap({ role: 'Assignee', status: 'locked', search: 'lock' }) }, queryParamMap: of(convertToParamMap({ role: 'Assignee', status: 'locked', search: 'lock' })) },
    });
    const { fixture, element, service } = setup();
    await settle(fixture);

    expect(service.list).toHaveBeenCalledTimes(1);
    expect(service.list).toHaveBeenCalledWith(expect.objectContaining({ role: 'Assignee', status: 'locked', search: 'lock', page: 1 }));
    expect((find(element, 'users-role-select') as HTMLSelectElement).value).toBe('Assignee');
    expect((find(element, 'users-status-select') as HTMLSelectElement).value).toBe('locked');
    expect((find(element, 'users-search-input') as HTMLInputElement).value).toBe('lock');
  });

  it('follows a link to the page it is already on, such as one from the assistant', async () => {
    const { fixture, element, service } = setup();
    await settle(fixture);
    const calls = service.list.mock.calls.length;

    await TestBed.inject(Router).navigateByUrl('/?status=locked');
    await settle(fixture);

    expect(service.list).toHaveBeenCalledTimes(calls + 1);
    expect(service.list).toHaveBeenLastCalledWith(expect.objectContaining({ status: 'locked', role: '' }));
    expect((find(element, 'users-status-select') as HTMLSelectElement).value).toBe('locked');
  });

  it('writes a chosen filter to the URL, so the same link works again after the filter was changed by hand', async () => {
    const { fixture, element, service } = setup();
    const router = TestBed.inject(Router);
    await router.navigateByUrl('/?status=locked');
    await settle(fixture);

    type(find(element, 'users-status-select') as HTMLSelectElement, 'active', 'change');
    await settle(fixture);
    expect(router.url).toBe('/?status=active');

    await router.navigateByUrl('/?status=locked');
    await settle(fixture);
    expect(service.list).toHaveBeenLastCalledWith(expect.objectContaining({ status: 'locked' }));
  });

  it('does not load the list twice for a filter the Admin chose, once the URL has caught up', async () => {
    const { fixture, element, service } = setup();
    await settle(fixture);
    const calls = service.list.mock.calls.length;

    type(find(element, 'users-role-select') as HTMLSelectElement, 'Admin', 'change');
    await settle(fixture);

    expect(service.list).toHaveBeenCalledTimes(calls + 1);
  });
});
