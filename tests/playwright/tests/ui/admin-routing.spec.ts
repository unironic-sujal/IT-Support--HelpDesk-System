import { Page, expect, test } from '@playwright/test';
import { assigneeNames, users } from '../support/env';
import { signInAs } from '../support/session';
import { getRequest, raiseAssigned } from '../support/workflow';

/** Clicks Save and waits for the API to answer, so a reload cannot cut the request off. */
async function save(page: Page): Promise<void> {
  const saved = page.waitForResponse((response) => response.url().endsWith('/api/admin/routing') && response.request().method() === 'PUT');
  await page.getByTestId('routing-save-btn').click();
  expect((await saved).status()).toBe(200);
  await expect(page.getByTestId('routing-save-btn')).toBeDisabled();
}

test('the Admin opens Assignee Routing, changes availability and a link, discards, then saves', async ({ page }) => {
  await signInAs(page, users.admin, '10.95.1.1');
  await page.goto('/dashboard');
  await page.getByTestId('nav-assignee-routing-link').click();

  await expect(page).toHaveURL(/\/admin\/routing$/);
  await expect(page.getByTestId('routing-title-text')).toHaveText('Assignee Routing & Availability');
  await expect(page.getByTestId('routing-assignee-name-text').first()).toBeVisible();
  expect(await page.getByTestId('routing-assignee-name-text').allTextContents()).toEqual(expect.arrayContaining([...assigneeNames]));
  await expect(page.getByTestId('routing-save-btn')).toBeDisabled();

  const sam = page.getByRole('switch', { name: 'Availability of Sam Assignee' });
  const samPrinter = page.getByLabel('Sam Assignee handles Printer & Peripherals');
  await expect(sam).toHaveText(/Available/);
  await expect(samPrinter).toBeChecked();

  // Discard puts everything back.
  await sam.click();
  await samPrinter.uncheck();
  await expect(sam).toHaveText(/Unavailable/);
  await expect(page.getByTestId('routing-save-btn')).toBeEnabled();
  await page.getByTestId('routing-discard-btn').click();
  await expect(sam).toHaveText(/Available/);
  await expect(samPrinter).toBeChecked();
  await expect(page.getByTestId('routing-save-btn')).toBeDisabled();

  // Save, reload: the change stuck.
  await sam.click();
  await samPrinter.uncheck();
  await save(page);
  await page.reload();
  await expect(sam).toHaveText(/Unavailable/);
  await expect(samPrinter).not.toBeChecked();

  // Put it back for the other tests.
  await sam.click();
  await samPrinter.check();
  await save(page);
  await page.reload();
  await expect(sam).toHaveText(/Available/);
  await expect(samPrinter).toBeChecked();
});

test('a sub-category nobody covers is flagged in the matrix', async ({ page }) => {
  await signInAs(page, users.admin, '10.95.1.2');
  await page.goto('/admin/routing');

  const passwordRow = page.getByTestId('routing-matrix-row').filter({ hasText: 'Password Reset' });
  await expect(passwordRow.getByTestId('routing-coverage-text')).toHaveText(/\d/);

  // Nobody covers a sub-category once every linked, available person is switched off (not saved).
  for (const name of ['Sam Assignee', 'Neha Assignee']) {
    await page.getByLabel(`${name} handles Password Reset & Account Unlock`).uncheck();
  }
  await expect(passwordRow.getByTestId('routing-coverage-text')).toHaveText('Nobody');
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
