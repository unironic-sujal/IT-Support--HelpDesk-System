import { expect, test } from '@playwright/test';
import { users } from '../support/env';
import { signInAs } from '../support/session';
import { getRequest, raiseAssigned } from '../support/workflow';

test('the Admin reaches All Requests from the menu, searches, filters by assignee and opens a request', async ({ page, request }) => {
  const scenario = await raiseAssigned(request, '10.98.1');
  const detail = await getRequest(request, scenario.admin, scenario.id);

  await signInAs(page, users.admin, '10.98.2.1');
  await page.goto('/dashboard');
  await page.getByTestId('nav-all-requests-link').click();

  await expect(page).toHaveURL(/\/admin\/requests/);
  await expect(page.getByTestId('all-requests-title-text')).toHaveText('All Requests');
  await expect(page.getByTestId('all-requests-tab-all-btn')).toHaveAttribute('aria-selected', 'true');
  // These five are always there, each with its count. "Reassign asked" joins them while an Assignee asks for it.
  await expect(page.getByTestId('all-requests-tabs').getByRole('tab')).toContainText([/All \(\d+\)/, /Open \(\d+\)/, /Unassigned \(\d+\)/, /Waiting for Approval \(\d+\)/, /Overdue \(\d+\)/]);

  // Search finds the request by reference and shows who raised it and who has it.
  await page.getByTestId('filter-search-input').fill(detail.reference);
  const row = page.getByTestId('all-requests-row');
  await expect(row).toHaveCount(1);
  await expect(row).toContainText(detail.reference);
  await expect(row.getByTestId('all-requests-assignee-text')).toHaveText(scenario.assigneeName);
  await expect(page).toHaveURL(new RegExp(`search=${detail.reference}`));

  // The assignee filter narrows to that person; another person shows nothing for this search.
  const select = page.getByTestId('filter-assignee-select');
  // The dropdown keeps room on the right for its arrow, so a long choice is never drawn under it.
  const rightPadding = await select.evaluate((element) => parseFloat(getComputedStyle(element).paddingRight));
  expect(rightPadding).toBeGreaterThanOrEqual(32);
  await select.selectOption({ label: scenario.assigneeName });
  await expect(row).toHaveCount(1);
  const other = (await select.locator('option').allTextContents()).find(
    (text) => text.includes('Assignee') && text !== scenario.assigneeName && !text.includes('Lena'),
  );
  await select.selectOption({ label: other! });
  await expect(page.getByTestId('all-requests-no-match-card')).toBeVisible();
  await page.getByTestId('all-requests-no-match-clear-btn').click();
  await expect(page.getByTestId('filter-search-input')).toHaveValue('');
  await expect(page).not.toHaveURL(/search=/);

  // Reassign opens the request, and the way back leads to All Requests.
  await page.getByTestId('filter-search-input').fill(detail.reference);
  await expect(row).toHaveCount(1);
  await row.getByTestId('all-requests-reassign-btn').click();
  await expect(page).toHaveURL(new RegExp(`/requests/${scenario.id}$`));
  await expect(page.getByText('Back to All Requests')).toBeVisible();
});

test('a quick view tab filters the list and is kept in the address', async ({ page }) => {
  await signInAs(page, users.admin, '10.98.3.1');
  await page.goto('/admin/requests');

  await page.getByTestId('all-requests-tab-overdue-btn').click();
  await expect(page).toHaveURL(/view=Overdue/);
  await expect(page.getByTestId('all-requests-tab-overdue-btn')).toHaveAttribute('aria-selected', 'true');
  await expect(page.getByTestId('all-requests-row').or(page.getByTestId('all-requests-no-match-card')).first()).toBeVisible();

  await page.reload();
  await expect(page.getByTestId('all-requests-tab-overdue-btn')).toHaveAttribute('aria-selected', 'true');
});

test('a Requester and an Assignee cannot open All Requests', async ({ page }) => {
  await signInAs(page, users.requester, '10.98.4.1');
  await page.goto('/admin/requests');
  await expect(page.getByTestId('all-requests-title-text')).toHaveCount(0);
  await expect(page).not.toHaveURL(/admin\/requests/);

  const assigneePage = await page.context().newPage();
  await signInAs(assigneePage, users.assignee, '10.98.4.2');
  await assigneePage.goto('/admin/requests');
  await expect(assigneePage.getByTestId('all-requests-title-text')).toHaveCount(0);
  await expect(assigneePage).not.toHaveURL(/admin\/requests/);
});
