import { expect, test } from '@playwright/test';
import { users } from '../support/env';
import { signInAs } from '../support/session';

function isoDate(daysFromToday: number): string {
  const date = new Date();
  date.setUTCDate(date.getUTCDate() + daysFromToday);
  return date.toISOString().slice(0, 10);
}

test('a Requester raises a VPN request, sees it wait for the manager, and the manager can open it', async ({ page, browser }) => {
  const title = `VPN for a client project ${Date.now()}`;
  await signInAs(page, users.requester, '10.99.7.1');
  await page.goto('/requests/new?mode=form');

  await expect(page.getByTestId('new-request-vpn-fields')).toHaveCount(0);
  await page.getByTestId('new-request-subcategory-select').selectOption({ label: 'VPN Access' });
  await expect(page.getByTestId('new-request-vpn-fields')).toBeVisible();
  await expect(page.getByTestId('new-request-approval-text')).toContainText('Required');

  // Only one to three months can be chosen, and three is the default.
  const options = await page.getByTestId('new-request-vpn-duration-select').locator('option').allTextContents();
  expect(options).toEqual(['1 month', '2 months', '3 months (max)']);
  await expect(page.getByTestId('new-request-vpn-duration-select')).toContainText('3 months (max)');

  await page.getByTestId('new-request-title-input').fill(title);
  await page.getByTestId('new-request-description-input').fill('I need to work from the client site next quarter.');
  await page.getByTestId('new-request-vpn-start-input').fill(isoDate(7));
  await expect(page.getByTestId('new-request-vpn-note-text')).toContainText('access ends on');
  await page.getByTestId('new-request-vpn-reason-input').fill('Client project that needs the internal systems.');
  await page.getByTestId('new-request-submit-btn').click();

  await expect(page).toHaveURL(/\/requests\/\d+$/);
  const url = page.url();
  await expect(page.getByTestId('request-detail-title-text')).toHaveText(title);
  await expect(page.getByTestId('request-status-badge')).toContainText('Approval');
  await expect(page.getByTestId('request-approval-decision-text')).toContainText('Waiting for a decision');
  await expect(page.getByTestId('request-approval-approver-text')).toContainText('Meera Manager');
  await expect(page.getByTestId('request-detail-vpn-duration-text')).toContainText('3 months');
  await expect(page.getByTestId('request-detail-vpn-end-text')).toBeVisible();
  await expect(page.getByTestId('request-detail-vpn-reason-text')).toContainText('Client project');
  await expect(page.getByTestId('request-detail-assignee-text')).toHaveText('Unassigned');
  await expect(page.getByTestId('request-history-item').first()).toContainText('Approval requested');

  // The manager signs in and opens the same link: it is theirs to decide, so it opens.
  const managerContext = await browser.newContext();
  const manager = await managerContext.newPage();
  await signInAs(manager, users.manager, '10.99.7.2');
  await manager.goto(url);
  await expect(manager.getByTestId('request-detail-title-text')).toHaveText(title);
  await expect(manager.getByTestId('request-approval-approver-text')).toContainText('Meera Manager');
  await managerContext.close();
});

test('the form refuses a past start date, a short reason and shows what is wrong', async ({ page }) => {
  await signInAs(page, users.requester, '10.99.7.3');
  await page.goto('/requests/new?mode=form');
  await page.getByTestId('new-request-subcategory-select').selectOption({ label: 'VPN Access' });
  await page.getByTestId('new-request-title-input').fill('VPN for a short project');
  await page.getByTestId('new-request-description-input').fill('I need to work from the client site.');

  await page.getByTestId('new-request-vpn-start-input').fill('2020-01-01');
  await page.getByTestId('new-request-vpn-reason-input').fill('too short');
  await page.getByTestId('new-request-submit-btn').click();

  await expect(page).toHaveURL(/\/requests\/new\?mode=form$/);
  await expect(page.getByText('Start date cannot be in the past.')).toBeVisible();
  await expect(page.getByText('Reason is too short.')).toBeVisible();
});

test('another sub-category does not show the VPN fields, and Account & Access shows the system field', async ({ page }) => {
  await signInAs(page, users.requester, '10.99.7.4');
  await page.goto('/requests/new?mode=form');

  await page.getByTestId('new-request-subcategory-select').selectOption({ label: 'VPN Access' });
  await expect(page.getByTestId('new-request-vpn-fields')).toBeVisible();
  await page.getByTestId('new-request-subcategory-select').selectOption({ label: 'Account & Access' });
  await expect(page.getByTestId('new-request-vpn-fields')).toHaveCount(0);
  await expect(page.getByTestId('new-request-target-system-input')).toBeVisible();
});
