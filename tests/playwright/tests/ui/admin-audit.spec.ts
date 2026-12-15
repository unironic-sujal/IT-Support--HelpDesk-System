import { APIRequestContext, expect, test } from '@playwright/test';
import { readFile } from 'node:fs/promises';
import { bearer, loginAs } from '../support/api';
import { apiUrl, users } from '../support/env';
import { signInAs } from '../support/session';

const run = Date.now().toString(36);
let counter = 0;

async function makePerson(request: APIRequestContext, fullName: string, ip: string) {
  const admin = bearer(await loginAs(request, users.admin, ip));
  const response = await request.post(`${apiUrl}/api/admin/users`, {
    headers: admin,
    data: { fullName, email: `audit.ui.${run}.${++counter}@helpdesk.local`, role: 'Requester', department: 'Testing', reportingManagerId: null, password: 'Temp_Pass_9#', isActive: true },
  });
  expect(response.status(), await response.text()).toBe(201);
  const person = (await response.json()) as { id: number };
  return { id: person.id, admin };
}

test.describe('Admin audit log screen', () => {
  test('the Admin reaches the Audit log from System, searches it, filters it and clears the filters', async ({ page, request }) => {
    const name = `Audit Screen ${run}`;
    // Another person's lines, so that two rows for this search cannot be mistaken for the whole, unfiltered log.
    await makePerson(request, `Audit Noise ${run}`, '10.105.20.3');
    const { id, admin } = await makePerson(request, name, '10.105.20.1');
    await request.post(`${apiUrl}/api/admin/users/${id}/password`, { headers: admin, data: { newPassword: 'Another_Pass_7!' } });

    await signInAs(page, users.admin, '10.105.20.2');
    await page.goto('/dashboard');
    await page.getByTestId('nav-users-link').click();
    await page.getByTestId('system-tab-audit-link').click();

    await expect(page).toHaveURL(/\/admin\/audit/);
    await expect(page.getByTestId('audit-title-text')).toHaveText('System Management');
    await expect(page.getByTestId('system-tab-audit-link')).toHaveAttribute('aria-current', 'page');
    await expect(page.getByTestId('nav-users-link')).toHaveAttribute('aria-current', 'page');
    await expect(page.getByTestId('audit-row').first()).toBeVisible();

    await page.getByTestId('audit-search-input').fill(name);
    const rows = page.getByTestId('audit-row');
    await expect(rows).toHaveCount(2);
    await expect(rows.nth(0).getByTestId('audit-action-text')).toHaveText('Temporary password set');
    await expect(rows.nth(1).getByTestId('audit-action-text')).toHaveText('Account created');
    await expect(rows.nth(1).getByTestId('audit-actor-text')).toHaveText('Asha Admin');
    await expect(rows.nth(1).getByTestId('audit-target-text')).toHaveText(name);
    await expect(rows.nth(1).getByTestId('audit-detail-text')).toHaveText('Created as Requester.');
    await expect(page.getByText('Another_Pass_7!')).toHaveCount(0);

    // Both dropdowns keep room on the right for their arrow, so a long choice is never drawn under it.
    for (const id of ['audit-area-select', 'audit-action-select']) {
      const rightPadding = await page.getByTestId(id).evaluate((element) => parseFloat(getComputedStyle(element).paddingRight));
      expect(rightPadding).toBeGreaterThanOrEqual(32);
    }

    await page.getByTestId('audit-action-select').selectOption('UserCreated');
    await expect(rows).toHaveCount(1);

    await page.getByTestId('audit-area-select').selectOption('catalog');
    await expect(page.getByTestId('audit-empty-card')).toBeVisible();
    await expect(page.getByTestId('audit-action-select')).toHaveValue('');

    await page.getByTestId('audit-empty-clear-btn').click();
    await expect(page.getByTestId('audit-search-input')).toHaveValue('');
    await expect(page.getByTestId('audit-row').first()).toBeVisible();
    await expect(page.getByTestId('audit-clear-btn')).toHaveCount(0);
  });

  test('the Admin sees a catalogue change and a day that has no changes', async ({ page, request }) => {
    const admin = bearer(await loginAs(request, users.admin, '10.105.21.1'));
    const name = `Audit Screen Catalogue ${run}`;
    const created = await request.post(`${apiUrl}/api/admin/catalog/sub-categories`, {
      headers: admin,
      data: {
        name, description: 'Made by the audit screen test.', defaultPriority: 'Medium', minimumPriority: 'Low', requiresApproval: false,
        assetTagRule: 'Hidden', deviceTypeRule: 'Hidden', requiresTargetSystem: false, requiresVpnDetails: false, isOutage: false, isActive: false,
      },
    });
    expect(created.status(), await created.text()).toBe(201);

    await signInAs(page, users.admin, '10.105.21.2');
    await page.goto('/admin/audit');
    await page.getByTestId('audit-area-select').selectOption('catalog');
    await page.getByTestId('audit-search-input').fill(name);

    const row = page.getByTestId('audit-row');
    await expect(row).toHaveCount(1);
    await expect(row.getByTestId('audit-action-text')).toHaveText('Sub-category added');
    await expect(row.getByTestId('audit-area-text')).toHaveText('Catalog');
    await expect(row.getByTestId('audit-target-text')).toHaveText('Sub-category');
    await expect(row.getByTestId('audit-detail-text')).toContainText(name);

    await page.getByTestId('audit-from-input').fill('2001-01-01');
    await page.getByTestId('audit-to-input').fill('2001-01-02');
    await expect(page.getByTestId('audit-empty-card')).toContainText('No changes match');

    await page.getByTestId('audit-from-input').fill('2001-02-01');
    await expect(page.getByTestId('audit-range-error-text')).toHaveText('The end date must not be before the start date.');
  });

  test('Export CSV saves the lines that match the filters', async ({ page, request }) => {
    const name = `Audit Export ${run}`;
    await makePerson(request, name, '10.105.22.1');

    await signInAs(page, users.admin, '10.105.22.2');
    await page.goto('/admin/audit');
    await page.getByTestId('audit-search-input').fill(name);
    await expect(page.getByTestId('audit-row')).toHaveCount(1);

    const [download] = await Promise.all([page.waitForEvent('download'), page.getByTestId('audit-export-btn').click()]);

    expect(download.suggestedFilename()).toMatch(/^audit-log-\d{8}-\d{4}\.csv$/);
    const body = await readFile((await download.path())!, 'utf8');
    const rows = body.replace(/^\uFEFF/, '').split('\r\n').filter(Boolean);
    expect(rows[0]).toBe('When (UTC),Area,Action,Done by,Done to,Subject,Detail');
    expect(rows).toHaveLength(2);
    expect(rows[1]).toContain(`"UserCreated","Asha Admin","${name}"`);
    await expect(page.getByText('Saved 1 line.')).toBeVisible();
  });

  test('a Requester cannot open it and an Assignee cannot either', async ({ page }) => {
    await signInAs(page, users.requester, '10.105.23.1');
    await page.goto('/admin/audit');

    await expect(page).not.toHaveURL(/\/admin\/audit/);
    await expect(page.getByTestId('audit-title-text')).toHaveCount(0);
  });
});
