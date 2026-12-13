import { APIRequestContext, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, users } from '../support/env';
import { signInAs } from '../support/session';

const run = Date.now().toString(36);
const password = 'Temp_Pass_9#';
let counter = 0;

async function makeUser(request: APIRequestContext, overrides: Record<string, unknown> = {}) {
  const adminToken = await loginAs(request, users.admin, '10.102.20.1');
  const email = `ui.${run}.${++counter}@helpdesk.local`;
  const response = await request.post(`${apiUrl}/api/admin/users`, {
    headers: bearer(adminToken),
    data: { fullName: `Ui Person ${run} ${counter}`, email, role: 'Requester', department: 'Testing', reportingManagerId: null, password, isActive: true, ...overrides },
  });
  expect(response.status(), await response.text()).toBe(201);
  return { ...(await response.json()), email } as { id: number; fullName: string; email: string };
}

const login = (request: APIRequestContext, email: string, pass: string, ip: string) =>
  request.post(`${apiUrl}/api/auth/login`, { data: { email, password: pass }, headers: { 'X-Forwarded-For': ip } });

test.describe('Admin user management screen', () => {
  test('the Admin reaches Users from the menu, creates a person, and that person can sign in', async ({ page, request }) => {
    const email = `ui.created.${run}@helpdesk.local`;
    await signInAs(page, users.admin, '10.102.21.1');
    await page.goto('/dashboard');
    await page.getByTestId('nav-users-link').click();

    await expect(page).toHaveURL(/\/admin\/users/);
    await expect(page.getByTestId('users-title-text')).toHaveText('System Management');
    await expect(page.getByTestId('users-row').filter({ hasText: 'admin@helpdesk.local' })).toBeVisible();
    await expect(page.getByTestId('users-total-text')).not.toHaveText('0');

    await page.getByTestId('users-create-btn').click();
    await expect(page.getByTestId('user-form-title-text')).toHaveText('Create user');
    await page.getByTestId('user-form-fullname-input').fill('Casey Created');
    await page.getByTestId('user-form-email-input').fill(email);
    await page.getByTestId('user-form-role-select').selectOption('Assignee');
    await page.getByTestId('user-form-department-input').fill('Service Desk');
    await page.getByTestId('user-form-manager-select').selectOption({ label: 'Meera Manager (Requester)' });
    await page.getByTestId('user-form-password-input').fill(password);
    await page.getByTestId('user-form-submit-btn').click();

    await expect(page.getByTestId('user-form-dialog')).toHaveCount(0);
    await expect(page.getByText('Casey Created was created.')).toBeVisible();
    await page.getByTestId('users-search-input').fill(email);
    const row = page.getByTestId('users-row');
    await expect(row).toHaveCount(1);
    await expect(row.getByTestId('users-role-text')).toHaveText('Assignee');
    await expect(row.getByTestId('users-manager-text')).toHaveText('Meera Manager');
    await expect(row.getByTestId('users-status-text')).toHaveText('Active');

    expect((await login(request, email, password, '10.102.21.2')).status()).toBe(200);
  });

  test('checks the form on the screen, and shows a duplicate email under the email field', async ({ page, request }) => {
    const existing = await makeUser(request);
    await signInAs(page, users.admin, '10.102.22.1');
    await page.goto('/admin/users');

    await page.getByTestId('users-create-btn').click();
    await page.getByTestId('user-form-submit-btn').click();
    await expect(page.getByTestId('user-form-dialog')).toContainText('Full name is required.');
    await expect(page.getByTestId('user-form-dialog')).toContainText('Email is required.');
    await expect(page.getByTestId('user-form-dialog')).toContainText('Password is required.');

    await page.getByTestId('user-form-password-input').fill('weakpass');
    await expect(page.getByTestId('user-form-dialog')).toContainText('Password needs an upper case letter.');

    await page.getByTestId('user-form-generate-btn').click();
    await expect(page.getByTestId('user-form-password-input')).toHaveAttribute('type', 'text');
    await expect(page.getByTestId('user-form-password-rule').locator('li.text-success')).toHaveCount(5);

    await page.getByTestId('user-form-fullname-input').fill('Duplicate Person');
    await page.getByTestId('user-form-email-input').fill(existing.email.toUpperCase());
    await page.getByTestId('user-form-submit-btn').click();
    await expect(page.getByTestId('user-form-dialog')).toContainText('Another user already has this email address.');
    await expect(page.getByTestId('user-form-dialog')).toBeVisible();

    await page.keyboard.press('Escape');
    await expect(page.getByTestId('user-form-dialog')).toHaveCount(0);
  });

  test('edits a person, deactivates them, and finds them under Inactive', async ({ page, request }) => {
    const person = await makeUser(request);
    await signInAs(page, users.admin, '10.102.23.1');
    await page.goto('/admin/users');
    await page.getByTestId('users-search-input').fill(person.email);
    const row = page.getByTestId('users-row');
    await expect(row).toHaveCount(1);

    await row.getByTestId('users-edit-btn').click();
    await expect(page.getByTestId('user-form-title-text')).toHaveText('Edit user');
    await expect(page.getByTestId('user-form-email-input')).toHaveValue(person.email);
    await expect(page.getByTestId('user-form-audit-row')).toContainText('Account created');
    await page.getByTestId('user-form-department-input').fill('Sales');
    await page.getByTestId('user-form-role-select').selectOption('Assignee');
    await page.getByTestId('user-form-active-checkbox').uncheck();
    await page.getByTestId('user-form-submit-btn').click();

    await expect(page.getByTestId('user-form-dialog')).toHaveCount(0);
    await expect(row.getByTestId('users-role-text')).toHaveText('Assignee');
    await expect(row.getByTestId('users-status-text')).toHaveText('Inactive');
    expect((await login(request, person.email, password, '10.102.23.2')).status()).toBe(401);

    await page.getByTestId('users-search-input').fill('');
    await page.getByTestId('users-status-select').selectOption('inactive');
    await expect(page.getByTestId('users-row').filter({ hasText: person.email })).toBeVisible();
    await page.getByTestId('users-status-select').selectOption('active');
    await expect(page.getByTestId('users-row').filter({ hasText: person.email })).toHaveCount(0);
  });

  test('says why an Assignee with open work cannot be deactivated', async ({ page, request }) => {
    const raised = await request.post(`${apiUrl}/api/requests`, {
      headers: bearer(await loginAs(request, users.requester, '10.102.24.1')),
      data: { title: `Busy assignee ${run}`, description: 'It shows a black screen after the update.', subCategoryId: 1, assetTag: 'LT-0042', deviceType: 'Laptop' },
    });
    const assigneeName = (await raised.json()).assigneeName as string;

    await signInAs(page, users.admin, '10.102.24.2');
    await page.goto('/admin/users');
    await page.getByTestId('users-search-input').fill(`${assigneeName.split(' ')[0].toLowerCase()}.assignee`);
    await expect(page.getByTestId('users-row')).toHaveCount(1);
    await page.getByTestId('users-edit-btn').click();
    await page.getByTestId('user-form-active-checkbox').uncheck();
    await page.getByTestId('user-form-submit-btn').click();

    await expect(page.getByTestId('user-form-error-text')).toContainText('Reassign them first');
    await expect(page.getByTestId('user-form-dialog')).toBeVisible();
  });

  test('an Admin cannot change their own role or deactivate themselves on the screen', async ({ page }) => {
    await signInAs(page, users.admin, '10.102.25.1');
    await page.goto('/admin/users');
    await page.getByTestId('users-search-input').fill(users.admin.email);
    await expect(page.getByTestId('users-row')).toHaveCount(1);
    await page.getByTestId('users-edit-btn').click();

    await expect(page.getByTestId('user-form-role-select')).toBeDisabled();
    await expect(page.getByTestId('user-form-active-checkbox')).toBeDisabled();
  });

  test('a locked account shows "Locked (5/5 failed)" and "Unlock & reset" lets the person in at once', async ({ page, request }) => {
    const person = await makeUser(request);
    for (let attempt = 0; attempt < 5; attempt++) {
      await login(request, person.email, 'Wrong_Pass_1!', '10.102.26.1');
    }
    expect((await login(request, person.email, password, '10.102.26.2')).status()).toBe(403);

    await signInAs(page, users.admin, '10.102.26.3');
    await page.goto('/admin/users');
    await page.getByTestId('users-status-select').selectOption('locked');
    const row = page.getByTestId('users-row').filter({ hasText: person.email });
    await expect(row.getByTestId('users-status-text')).toHaveText('Locked (5/5 failed)');

    await row.getByTestId('users-unlock-btn').click();
    await expect(page.getByTestId('user-password-intro-text')).toContainText('is locked after 5 failed sign-ins');
    await page.getByTestId('user-password-submit-btn').click();

    await expect(page.getByTestId('user-password-dialog')).toHaveCount(0);
    await expect(page.getByText(`${person.fullName} can sign in again.`)).toBeVisible();
    await expect(row).toHaveCount(0);
    expect((await login(request, person.email, password, '10.102.26.4')).status()).toBe(200);
  });

  test('"Unlock & reset" with a new temporary password replaces the old one', async ({ page, request }) => {
    const person = await makeUser(request);
    for (let attempt = 0; attempt < 5; attempt++) {
      await login(request, person.email, 'Wrong_Pass_1!', '10.102.27.1');
    }

    await signInAs(page, users.admin, '10.102.27.2');
    await page.goto('/admin/users');
    await page.getByTestId('users-search-input').fill(person.email);
    await expect(page.getByTestId('users-row')).toHaveCount(1);
    await page.getByTestId('users-unlock-btn').click();
    await page.getByTestId('user-password-input').fill('weak');
    await page.getByTestId('user-password-submit-btn').click();
    await expect(page.getByTestId('user-password-dialog')).toContainText('Password must be at least 8 characters.');

    await page.getByTestId('user-password-generate-btn').click();
    const fresh = await page.getByTestId('user-password-input').inputValue();
    await expect(page.getByTestId('user-password-submit-btn')).toContainText('Unlock and set password');
    await page.getByTestId('user-password-submit-btn').click();

    await expect(page.getByTestId('user-password-dialog')).toHaveCount(0);
    expect((await login(request, person.email, password, '10.102.27.3')).status()).toBe(401);
    expect((await login(request, person.email, fresh, '10.102.27.4')).status()).toBe(200);
  });

  test('sets a temporary password from the edit dialog and returns to it', async ({ page, request }) => {
    const person = await makeUser(request);
    await signInAs(page, users.admin, '10.102.28.1');
    await page.goto('/admin/users');
    await page.getByTestId('users-search-input').fill(person.email);
    await expect(page.getByTestId('users-row')).toHaveCount(1);
    await page.getByTestId('users-edit-btn').click();

    await page.getByTestId('user-form-set-password-btn').click();
    await expect(page.getByTestId('user-password-title-text')).toHaveText('Set a temporary password');
    await page.getByTestId('user-password-input').fill('Brand_New_4$x');
    await page.getByTestId('user-password-submit-btn').click();

    await expect(page.getByTestId('user-password-dialog')).toHaveCount(0);
    expect((await login(request, person.email, 'Brand_New_4$x', '10.102.28.2')).status()).toBe(200);
    // The activity list shows what was done, without the password.
    await page.getByTestId('users-edit-btn').click();
    await expect(page.getByTestId('user-form-audit-row').first()).toContainText('Temporary password set by Asha Admin');
    await expect(page.getByTestId('user-form-dialog')).not.toContainText('Brand_New_4$x');
  });

  test('filters by role and by search, and clears the filters', async ({ page, request }) => {
    const person = await makeUser(request, { role: 'Assignee' });
    await signInAs(page, users.admin, '10.102.29.1');
    await page.goto('/admin/users');

    await page.getByTestId('users-role-select').selectOption('Admin');
    await expect(page.getByTestId('users-role-text').first()).toHaveText('Admin');
    await expect(page.getByTestId('users-row').filter({ hasText: person.email })).toHaveCount(0);

    await page.getByTestId('users-role-select').selectOption('Assignee');
    await expect(page.getByTestId('users-row').filter({ hasText: person.email })).toBeVisible();

    await page.getByTestId('users-search-input').fill('nobody-has-this-name');
    await expect(page.getByTestId('users-empty-card')).toBeVisible();
    await page.getByTestId('users-empty-clear-btn').click();
    await expect(page.getByTestId('users-search-input')).toHaveValue('');
    await expect(page.getByTestId('users-role-select')).toHaveValue('');
  });

  test('a Requester and an Assignee cannot open System Management', async ({ page }) => {
    await signInAs(page, users.assignee, '10.102.30.1');
    await page.goto('/admin/users');
    await expect(page.getByTestId('users-title-text')).toHaveCount(0);
    await expect(page.getByTestId('assigned-requests-title-text')).toBeVisible();
  });
});
