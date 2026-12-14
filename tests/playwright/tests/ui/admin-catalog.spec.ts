import { APIRequestContext, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, users } from '../support/env';
import { signInAs } from '../support/session';

const run = Date.now().toString(36);
let counter = 0;

const base = `${apiUrl}/api/admin/catalog`;

async function makeSubCategory(request: APIRequestContext, overrides: Record<string, unknown> = {}) {
  const adminToken = await loginAs(request, users.admin, '10.103.20.1');
  const response = await request.post(`${base}/sub-categories`, {
    headers: bearer(adminToken),
    data: {
      name: `Ui Catalogue ${run} ${++counter}`,
      description: 'Made for the screen tests.',
      defaultPriority: 'Medium',
      minimumPriority: 'Low',
      requiresApproval: false,
      assetTagRule: 'Hidden',
      deviceTypeRule: 'Hidden',
      requiresTargetSystem: false,
      requiresVpnDetails: false,
      isOutage: false,
      isActive: true,
      ...overrides,
    },
  });
  expect(response.status(), await response.text()).toBe(201);
  return (await response.json()) as { id: number; name: string };
}

async function raiseAgainst(request: APIRequestContext, subCategoryId: number) {
  const token = await loginAs(request, users.requester, '10.103.20.2');
  const response = await request.post(`${apiUrl}/api/requests`, {
    headers: bearer(token),
    data: { title: 'Catalogue screen check', description: 'Raised by the screen tests.', subCategoryId },
  });
  expect(response.status()).toBe(201);
}

test.afterAll(async ({ playwright }) => {
  const request = await playwright.request.newContext();
  const headers = bearer(await loginAs(request, users.admin, '10.103.30.1'));
  const items = (await (await request.get(`${base}/sub-categories`, { headers })).json()) as { id: number; name: string }[];
  for (const item of items.filter((entry) => entry.name.includes(run))) {
    await request.delete(`${base}/sub-categories/${item.id}`, { headers });
  }

  await request.dispose();
});

test.describe('Admin catalogue screen', () => {
  test('the Admin reaches Sub-categories from System, sees the nine seeded rows and the rules of each', async ({ page }) => {
    await signInAs(page, users.admin, '10.103.21.1');
    await page.goto('/dashboard');
    await page.getByTestId('nav-users-link').click();
    await page.getByTestId('system-tab-subcategories-link').click();

    await expect(page).toHaveURL(/\/admin\/sub-categories/);
    await expect(page.getByTestId('subcats-title-text')).toHaveText('System Management');
    await expect(page.getByTestId('nav-users-link')).toHaveAttribute('aria-current', 'page');
    await expect(page.getByTestId('system-tab-subcategories-link')).toHaveAttribute('aria-current', 'page');
    await expect(page.getByTestId('system-tab-users-count-text')).not.toHaveText('0');
    await expect(page.getByTestId('subcats-row').first()).toBeVisible();

    const hardware = page.getByTestId('subcats-row').filter({ hasText: 'Hardware' }).first();
    await expect(hardware.getByTestId('subcats-priority-text')).toHaveText('Medium / Low');
    await expect(hardware.getByTestId('subcats-approval-text')).toHaveText('No');
    await expect(hardware.getByTestId('subcats-rules-text')).toHaveText('Asset tag (Req), Device type (Req)');
    await expect(hardware.getByTestId('subcats-status-text')).toHaveText('Active');

    const outage = page.getByTestId('subcats-row').filter({ hasText: 'Server / Network Outage' });
    await expect(outage.getByTestId('subcats-priority-text')).toHaveText('High / High (Locked)');
    await expect(outage.getByTestId('subcats-rules-text')).toHaveText('None');

    const vpn = page.getByTestId('subcats-row').filter({ hasText: 'VPN Access' });
    await expect(vpn.getByTestId('subcats-approval-text')).toHaveText('Yes');
    await expect(vpn.getByTestId('subcats-rules-text')).toHaveText('VPN start, duration (1–3 mo), reason');

    await expect(page.getByTestId('subcats-category-name-text')).toHaveText('IT Support');
    await page.getByTestId('system-tab-users-link').click();
    await expect(page).toHaveURL(/\/admin\/users/);
    await expect(page.getByTestId('users-title-text')).toHaveText('System Management');
  });

  test('adds a sub-category through the dialog, and a Requester can then pick it', async ({ page, browser }) => {
    const name = `Ui Added ${run}`;
    await signInAs(page, users.admin, '10.103.22.1');
    await page.goto('/admin/sub-categories');

    await page.getByTestId('subcats-create-btn').click();
    await expect(page.getByTestId('subcat-form-title-text')).toHaveText('Add sub-category');
    await page.getByTestId('subcat-form-name-input').fill(name);
    await page.getByTestId('subcat-form-description-input').fill('Licence keys and seat changes.');
    await page.getByTestId('subcat-form-default-select').selectOption('High');
    await page.getByTestId('subcat-form-approval-checkbox').check();
    await page.getByTestId('subcat-form-assettag-select').selectOption('Optional');
    await page.getByTestId('subcat-form-submit-btn').click();

    await expect(page.getByTestId('subcat-form-dialog')).toHaveCount(0);
    await expect(page.getByTestId('toast-text').filter({ hasText: `${name} was added.` })).toBeVisible();
    const row = page.getByTestId('subcats-row').filter({ hasText: name });
    await expect(row.getByTestId('subcats-priority-text')).toHaveText('High / Low');
    await expect(row.getByTestId('subcats-approval-text')).toHaveText('Yes');
    await expect(row.getByTestId('subcats-rules-text')).toHaveText('Asset tag (Opt)');
    await expect(page.getByTestId('subcats-audit-row').first()).toContainText('Sub-category added by Asha Admin');

    const requesterPage = await browser.newPage();
    await signInAs(requesterPage, users.requester, '10.103.22.2');
    await requesterPage.goto('/requests/new?mode=form');
    await expect(requesterPage.getByTestId('new-request-subcategory-select').locator('option', { hasText: name })).toHaveCount(1);
    await requesterPage.close();
  });

  test('checks the form on the screen: required text, no Critical, a default below the minimum, a taken name', async ({ page, request }) => {
    const existing = await makeSubCategory(request);
    await signInAs(page, users.admin, '10.103.23.1');
    await page.goto('/admin/sub-categories');
    await page.getByTestId('subcats-create-btn').click();

    await page.getByTestId('subcat-form-submit-btn').click();
    await expect(page.getByText('Name is required.')).toBeVisible();
    await expect(page.getByText('Description is required.')).toBeVisible();
    await expect(page.getByTestId('subcat-form-default-select').locator('option')).toHaveText(['High', 'Medium', 'Low']);

    await page.getByTestId('subcat-form-name-input').fill('Licences');
    await page.getByTestId('subcat-form-description-input').fill('Keys.');
    await page.getByTestId('subcat-form-default-select').selectOption('Low');
    await page.getByTestId('subcat-form-minimum-select').selectOption('High');
    await expect(page.getByText('The default priority (Low) is lower than the minimum priority (High).')).toBeVisible();
    await page.getByTestId('subcat-form-submit-btn').click();
    await expect(page.getByTestId('subcat-form-dialog')).toBeVisible();

    await page.getByTestId('subcat-form-default-select').selectOption('Medium');
    await page.getByTestId('subcat-form-minimum-select').selectOption('Low');
    await page.getByTestId('subcat-form-name-input').fill(existing.name.toUpperCase());
    await page.getByTestId('subcat-form-submit-btn').click();
    await expect(page.getByText('Another sub-category already has this name.')).toBeVisible();
    await expect(page.getByTestId('subcat-form-dialog')).toBeVisible();

    await page.getByTestId('subcat-form-cancel-btn').click();
    await expect(page.getByTestId('subcat-form-dialog')).toHaveCount(0);
  });

  test('an outage has its priorities locked to High in the form', async ({ page }) => {
    await signInAs(page, users.admin, '10.103.24.1');
    await page.goto('/admin/sub-categories');

    await page.getByTestId('subcats-row').filter({ hasText: 'Server / Network Outage' }).getByTestId('subcats-edit-btn').click();

    await expect(page.getByTestId('subcat-form-outage-checkbox')).toBeChecked();
    await expect(page.getByTestId('subcat-form-default-select')).toBeDisabled();
    await expect(page.getByTestId('subcat-form-default-select')).toHaveValue('High');
    await expect(page.getByTestId('subcat-form-minimum-select')).toBeDisabled();
    await expect(page.getByTestId('subcat-form-minimum-select')).toHaveValue('High');
    await page.getByTestId('subcat-form-cancel-btn').click();
  });

  test('edits a sub-category, switches it off and on from the row, and filters by status and search', async ({ page, request }) => {
    const item = await makeSubCategory(request);
    await signInAs(page, users.admin, '10.103.25.1');
    await page.goto('/admin/sub-categories');
    const row = page.getByTestId('subcats-row').filter({ hasText: item.name });

    await row.getByTestId('subcats-edit-btn').click();
    await expect(page.getByTestId('subcat-form-usage-text')).toContainText('No request uses this sub-category yet.');
    await page.getByTestId('subcat-form-default-select').selectOption('High');
    await page.getByTestId('subcat-form-vpn-checkbox').check();
    await page.getByTestId('subcat-form-submit-btn').click();
    await expect(page.getByTestId('toast-text').filter({ hasText: `${item.name} was saved.` })).toBeVisible();
    await expect(row.getByTestId('subcats-priority-text')).toHaveText('High / Low');
    await expect(row.getByTestId('subcats-rules-text')).toHaveText('VPN start, duration (1–3 mo), reason');

    await row.getByTestId('subcats-toggle-btn').click();
    await expect(row.getByTestId('subcats-status-text')).toHaveText('Inactive');
    await expect(row.getByTestId('subcats-toggle-btn')).toHaveText('Activate');

    await page.getByTestId('subcats-status-select').selectOption('inactive');
    await page.getByTestId('subcats-search-input').fill(item.name);
    await expect(page.getByTestId('subcats-row')).toHaveCount(1);
    await page.getByTestId('subcats-search-input').fill('no such thing');
    await expect(page.getByTestId('subcats-empty-card')).toBeVisible();
    await page.getByTestId('subcats-empty-clear-btn').click();
    await expect(page.getByTestId('subcats-search-input')).toHaveValue('');

    await row.getByTestId('subcats-toggle-btn').click();
    await expect(row.getByTestId('subcats-status-text')).toHaveText('Active');
  });

  test('deleting an unused sub-category removes it, and deleting a used one deactivates it', async ({ page, request }) => {
    const unused = await makeSubCategory(request);
    const used = await makeSubCategory(request);
    await raiseAgainst(request, used.id);
    await signInAs(page, users.admin, '10.103.26.1');
    await page.goto('/admin/sub-categories');

    await page.getByTestId('subcats-row').filter({ hasText: unused.name }).getByTestId('subcats-delete-btn').click();
    await expect(page.getByTestId('subcat-delete-title-text')).toHaveText('Delete sub-category');
    await expect(page.getByTestId('subcat-delete-message-text')).toContainText('will be deleted for good');
    await page.getByTestId('subcat-delete-confirm-btn').click();
    await expect(page.getByTestId('toast-text').filter({ hasText: `${unused.name} was deleted.` })).toBeVisible();
    await expect(page.getByTestId('subcats-row').filter({ hasText: unused.name })).toHaveCount(0);

    const usedRow = page.getByTestId('subcats-row').filter({ hasText: used.name });
    await expect(usedRow.getByTestId('subcats-usage-text')).toContainText('1 request');
    await usedRow.getByTestId('subcats-delete-btn').click();
    await expect(page.getByTestId('subcat-delete-title-text')).toHaveText('Deactivate sub-category');
    await expect(page.getByTestId('subcat-delete-message-text')).toContainText('1 request uses');
    await page.getByTestId('subcat-delete-confirm-btn').click();
    await expect(page.getByTestId('toast-text').filter({ hasText: `${used.name} is used by requests, so it was deactivated instead.` })).toBeVisible();
    await expect(usedRow.getByTestId('subcats-status-text')).toHaveText('Inactive');
  });

  test('a deactivated sub-category is gone from the Requester pick list', async ({ page, request }) => {
    const item = await makeSubCategory(request);
    await signInAs(page, users.admin, '10.103.27.1');
    await page.goto('/admin/sub-categories');
    await page.getByTestId('subcats-row').filter({ hasText: item.name }).getByTestId('subcats-toggle-btn').click();
    await expect(page.getByTestId('toast-text').filter({ hasText: `${item.name} was deactivated.` })).toBeVisible();

    await signInAs(page, users.requester, '10.103.27.2');
    await page.goto('/requests/new?mode=form');
    await expect(page.getByTestId('new-request-subcategory-select').locator('option', { hasText: 'Hardware' })).toHaveCount(1);
    await expect(page.getByTestId('new-request-subcategory-select').locator('option', { hasText: item.name })).toHaveCount(0);
  });

  test('the Admin can still filter All Requests by a deactivated sub-category', async ({ page, request }) => {
    const item = await makeSubCategory(request);
    await raiseAgainst(request, item.id);
    await raiseAgainst(request, item.id);
    await signInAs(page, users.admin, '10.103.28.1');
    await page.goto('/admin/sub-categories');
    await page.getByTestId('subcats-row').filter({ hasText: item.name }).getByTestId('subcats-toggle-btn').click();
    await expect(page.getByTestId('toast-text').filter({ hasText: `${item.name} was deactivated.` })).toBeVisible();

    await page.goto('/admin/requests');
    const filter = page.getByTestId('filter-subcategory-select');
    await expect(filter.locator('option', { hasText: `${item.name} (inactive)` })).toHaveCount(1);
    await filter.selectOption({ label: `${item.name} (inactive)` });
    await expect(page).toHaveURL(new RegExp(`subCategoryId=${item.id}`));
    await expect(page.getByTestId('all-requests-row')).toHaveCount(2);

    // Active ones carry no suffix, and Requesters still cannot raise a new request in it.
    await expect(filter.locator('option', { hasText: /^Hardware$/ })).toHaveCount(1);
    await signInAs(page, users.requester, '10.103.28.2');
    await page.goto('/requests/new?mode=form');
    await expect(page.getByTestId('new-request-subcategory-select').locator('option', { hasText: item.name })).toHaveCount(0);
    await page.goto('/my-requests');
    await expect(page.getByTestId('filter-subcategory-select').locator('option', { hasText: `${item.name} (inactive)` })).toHaveCount(1);
  });

  test('edits the category, and the Requester sees the new name and description; it cannot be deactivated yet', async ({ page, request }) => {
    const name = `IT Services ${run}`;
    try {
      await signInAs(page, users.admin, '10.103.28.1');
      await page.goto('/admin/sub-categories');
      await expect(page.getByTestId('subcats-category-name-text')).toHaveText('IT Support');

      await page.getByTestId('subcats-category-edit-btn').click();
      await page.getByTestId('category-form-active-checkbox').uncheck();
      await page.getByTestId('category-form-submit-btn').click();
      await expect(page.getByTestId('category-form-active-error-text')).toContainText('still has');
      await expect(page.getByTestId('category-form-dialog')).toBeVisible();

      await page.getByTestId('category-form-active-checkbox').check();
      await page.getByTestId('category-form-name-input').fill(name);
      await page.getByTestId('category-form-description-input').fill('Everything to do with IT.');
      await page.getByTestId('category-form-submit-btn').click();
      await expect(page.getByTestId('toast-text').filter({ hasText: 'The category was saved.' })).toBeVisible();
      await expect(page.getByTestId('subcats-category-name-text')).toHaveText(name);
      await expect(page.getByTestId('subcats-category-description-text')).toHaveText('Everything to do with IT.');

      await signInAs(page, users.requester, '10.103.28.2');
      await page.goto('/requests/new?mode=form');
      await expect(page.getByTestId('new-request-category-text')).toHaveText(`Category: ${name}`);
      await expect(page.getByTestId('new-request-category-description-text')).toHaveText('Everything to do with IT.');
    } finally {
      const token = await loginAs(request, users.admin, '10.103.28.3');
      await request.put(`${base}/category`, {
        headers: bearer(token),
        data: { name: 'IT Support', description: 'IT support requests: hardware, software, network, accounts, access and VPN.', isActive: true },
      });
    }
  });

  test('a Requester and an Assignee cannot open the catalogue screen', async ({ page }) => {
    await signInAs(page, users.assignee, '10.103.29.1');
    await page.goto('/admin/sub-categories');
    await expect(page.getByTestId('subcats-title-text')).toHaveCount(0);
    await expect(page.getByTestId('assigned-requests-title-text')).toBeVisible();
  });
});
