import { Locator, Page, expect, test } from '@playwright/test';
import { assigneeNames, users } from '../support/env';
import { signInAs } from '../support/session';
import { getRequest, raiseAssigned } from '../support/workflow';

/** Does something that saves and waits for the API to answer, so a reload cannot cut the request off. */
async function saving(page: Page, act: () => Promise<void>): Promise<unknown> {
  const saved = page.waitForResponse((response) => response.url().endsWith('/api/admin/routing') && response.request().method() === 'PUT');
  await act();
  const response = await saved;
  expect(response.status()).toBe(200);
  return response.request().postDataJSON();
}

async function openRouting(page: Page, search: string): Promise<Locator> {
  await page.goto('/admin/routing');
  await page.getByTestId('routing-search-input').fill(search);
  await expect(page.getByTestId('routing-row')).toHaveCount(1);
  return page.getByTestId('routing-row');
}

test('the Admin marks an Assignee unavailable from the list with the keyboard, and undoes it', async ({ page }) => {
  await signInAs(page, users.admin, '10.95.1.1');
  await page.goto('/dashboard');
  await page.getByTestId('nav-assignee-routing-link').click();
  await expect(page).toHaveURL(/\/admin\/routing$/);
  await expect(page.getByTestId('routing-title-text')).toHaveText('Assignee Routing & Availability');

  const sam = await openRouting(page, 'Sam Assignee');
  const availability = sam.getByTestId('routing-availability-btn');
  await expect(availability).toHaveText(/^\s*Available/);

  // Down opens the menu on its first choice, down again goes to the second.
  await availability.focus();
  await page.keyboard.press('Enter');
  await expect(page.getByTestId('routing-availability-menu')).toBeVisible();
  await expect(page.getByTestId('routing-set-available-btn')).toHaveAttribute('aria-checked', 'true');
  await page.keyboard.press('ArrowDown');
  await expect(page.getByTestId('routing-set-unavailable-btn')).toBeFocused();
  const sent = (await saving(page, () => page.keyboard.press('Enter'))) as { assignees: object[] };
  expect(sent.assignees).toHaveLength(1);
  expect(Object.keys(sent.assignees[0]).sort()).toEqual(['id', 'isAvailable']);

  await expect(availability).toHaveText(/Unavailable/);
  await expect(availability).toBeFocused();
  await expect(page.getByTestId('toast-text')).toContainText('Sam Assignee is now unavailable.');

  await saving(page, () => page.getByTestId('toast-action-btn').click());
  await expect(availability).toHaveText(/^\s*Available/);
  await page.reload();
  await page.getByTestId('routing-search-input').fill('Sam Assignee');
  await expect(availability).toHaveText(/^\s*Available/);
});

test('the Admin changes what an Assignee handles in the panel, and it stays', async ({ page }) => {
  await signInAs(page, users.admin, '10.95.1.2');
  const sam = await openRouting(page, 'Sam Assignee');
  const panel = page.getByTestId('routing-panel');
  const printers = panel.getByRole('checkbox', { name: 'Printer & Peripherals' });

  // Cancel saves nothing.
  await sam.getByTestId('routing-edit-btn').click();
  await expect(panel.getByTestId('routing-panel-title-text')).toHaveText('Sam Assignee');
  await expect(panel.getByTestId('routing-panel-save-btn')).toBeDisabled();
  await expect(printers).toBeChecked();
  await printers.uncheck();
  await panel.getByTestId('routing-panel-cancel-btn').click();
  await expect(panel).toBeHidden();

  await sam.getByTestId('routing-edit-btn').click();
  await expect(printers).toBeChecked();
  await printers.uncheck();
  await saving(page, () => panel.getByTestId('routing-panel-save-btn').click());
  await expect(panel).toBeHidden();
  await page.reload();
  await page.getByTestId('routing-search-input').fill('Sam Assignee');
  await sam.getByTestId('routing-edit-btn').click();
  await expect(printers).not.toBeChecked();

  // Put it back for the other tests.
  await printers.check();
  await saving(page, () => panel.getByTestId('routing-panel-save-btn').click());
  await expect(panel).toBeHidden();
});

test('the summary counts who can take each sub-category and filters the list', async ({ page }) => {
  await signInAs(page, users.admin, '10.95.1.5');
  await page.goto('/admin/routing');

  const passwordReset = page.getByTestId('routing-cover-btn').filter({ hasText: 'Password Reset' });
  await expect(passwordReset.getByTestId('routing-coverage-text')).toHaveText(/^\d+ available$/);
  const count = parseInt((await passwordReset.getByTestId('routing-coverage-text').textContent())!, 10);

  await passwordReset.click();
  await page.getByTestId('routing-filter-available-btn').click();
  await expect(page.getByTestId('routing-sub-category-chip')).toHaveText(/Handles Password Reset & Account Unlock/);
  await expect(page.getByTestId('pagination-summary-text')).toHaveText(new RegExp(`of ${count} Assignees$`));
});

test('only an Admin can open the routing page', async ({ page }) => {
  await signInAs(page, users.assignee, '10.95.1.3');
  await page.goto('/admin/routing');

  await expect(page.getByTestId('assigned-requests-title-text')).toHaveText('Assigned Requests');
});

test('an Admin reassigns a request from the request page', async ({ page, request }) => {
  const s = await raiseAssigned(request, '10.95.2');
  const target = assigneeNames.find((name) => name !== s.assigneeName)!;

  await signInAs(page, users.admin, '10.95.1.4');
  await page.goto(`/requests/${s.id}`);

  await expect(page.getByTestId('assign-card')).toContainText('Reassign request');
  await expect(page.getByTestId('priority-card')).toBeVisible();
  await expect(page.getByTestId('request-start-btn')).toBeVisible();

  await page.getByTestId('assign-btn').click();
  await expect(page.getByTestId('assign-card')).toContainText('Assignee is required');

  const option = page.getByTestId('assign-select').locator('option', { hasText: target });
  await page.getByTestId('assign-select').selectOption((await option.getAttribute('value'))!);
  await page.getByTestId('assign-btn').click();

  await expect(page.getByTestId('request-detail-assignee-text')).toHaveText(target);
  await expect(page.getByTestId('request-history-item').first()).toContainText(`Reassigned from ${s.assigneeName} to ${target}`);
  expect((await getRequest(request, s.admin, s.id)).assigneeName).toBe(target);
});
