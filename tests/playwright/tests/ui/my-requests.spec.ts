import { expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { SubCategory } from '../support/data';
import { apiUrl, users } from '../support/env';
import { signInAs } from '../support/session';
import { changeStatus, raiseAssigned } from '../support/workflow';

const tag = `uilist${Date.now()}`;

test.beforeAll(async ({ playwright }) => {
  const request = await playwright.request.newContext();
  const headers = bearer(await loginAs(request, users.otherRequester, '10.60.0.1'));
  const bodies = [
    { title: `${tag} outage`, description: 'Nobody in the office can send mail.', subCategoryId: SubCategory.Outage },
    { title: `${tag} wifi`, description: 'The Wi-Fi drops in the meeting room.', subCategoryId: SubCategory.Network },
  ];
  for (const body of bodies) {
    expect((await request.post(`${apiUrl}/api/requests`, { headers, data: body })).status()).toBe(201);
  }
  await request.dispose();
});

test('the summary, search and priority filter narrow the list and the URL keeps them', async ({ page }) => {
  await signInAs(page, users.otherRequester, '10.60.0.2');
  await page.goto('/my-requests');

  await expect(page.getByTestId('my-requests-active-stat')).toBeVisible();

  await page.getByTestId('filter-search-input').fill(tag);
  await expect(page.getByTestId('my-requests-row')).toHaveCount(2);

  await page.getByTestId('filter-priority-select').selectOption('High');
  await expect(page.getByTestId('my-requests-row')).toHaveCount(1);
  await expect(page.getByTestId('my-requests-row')).toContainText('outage');
  await expect(page).toHaveURL(/priority=High/);

  await page.reload();
  await expect(page.getByTestId('my-requests-row')).toHaveCount(1);
  await expect(page.getByTestId('filter-priority-select')).toHaveValue('High');
});

test('a search with no match offers to clear the filters', async ({ page }) => {
  await signInAs(page, users.otherRequester, '10.60.0.3');
  await page.goto('/my-requests');

  await page.getByTestId('filter-search-input').fill('zzz-no-such-request');
  await expect(page.getByTestId('my-requests-no-match-card')).toBeVisible();

  await page.getByTestId('my-requests-no-match-clear-btn').click();
  await expect(page.getByTestId('my-requests-no-match-card')).toHaveCount(0);
  await expect(page.getByTestId('my-requests-row').first()).toBeVisible();
});

test('there are no quick-start tiles above the list, and the Raise a request button opens the form', async ({ page }) => {
  await signInAs(page, users.otherRequester, '10.60.0.4');
  await page.goto('/my-requests');
  await expect(page.getByTestId('my-requests-row').first()).toBeVisible();

  await expect(page.getByTestId('my-requests-quickstart-link')).toHaveCount(0);
  await page.getByTestId('my-requests-new-btn').click();
  await expect(page).toHaveURL(/\/requests\/new$/);
});

test('the quick views narrow the list by status and the URL keeps the choice', async ({ page }) => {
  await signInAs(page, users.otherRequester, '10.60.0.6');
  await page.goto('/my-requests');
  await page.getByTestId('filter-search-input').fill(tag);
  await expect(page.getByTestId('my-requests-row')).toHaveCount(2);
  await expect(page.getByTestId('my-requests-view-all-btn')).toHaveAttribute('aria-selected', 'true');
  await expect(page.getByTestId('my-requests-view-all-btn').getByTestId('my-requests-view-count-text')).toHaveText(/\(\d+\)/);
  await expect(page.getByTestId('my-requests-view-resolved-btn').getByTestId('my-requests-view-count-text')).toHaveText(/\(\d+\)/);

  await page.getByTestId('my-requests-view-open-btn').click();
  await expect(page).toHaveURL(/open=true/);
  await expect(page.getByTestId('my-requests-view-open-btn')).toHaveAttribute('aria-selected', 'true');
  await expect(page.getByTestId('my-requests-row')).toHaveCount(2);

  await page.getByTestId('my-requests-view-resolved-btn').click();
  await expect(page).toHaveURL(/status=Resolved/);
  await expect(page).not.toHaveURL(/open=true/);
  await expect(page.getByTestId('my-requests-no-match-card')).toBeVisible();

  await page.getByTestId('my-requests-view-new-btn').click();
  await expect(page).toHaveURL(/status=New/);
  await expect(page.getByTestId('filter-status-select')).toHaveValue('New');
  await expect(page.getByTestId('my-requests-row')).toHaveCount(2);

  await page.getByTestId('my-requests-view-all-btn').click();
  await expect(page).not.toHaveURL(/status=|open=/);
  await expect(page.getByTestId('my-requests-view-all-btn')).toHaveAttribute('aria-selected', 'true');
  await expect(page.getByTestId('my-requests-row')).toHaveCount(2);
});

test('a request that waits for the Requester is flagged, and the banner narrows the list to it and back', async ({ page, request }) => {
  const scenario = await raiseAssigned(request, '10.60.6');
  expect((await changeStatus(request, scenario.assignee, scenario.id, { toStatus: 'InProgress' })).status()).toBe(200);
  const asked = await changeStatus(request, scenario.assignee, scenario.id, {
    toStatus: 'BlockedWaitingForApproval',
    holdReason: 'Information',
    comment: 'Which laptop model is it?',
  });
  expect(asked.status(), await asked.text()).toBe(200);
  await signInAs(page, users.requester, '10.60.6.9');
  await page.goto('/my-requests');

  await expect(page.getByTestId('my-requests-needs-reply-text')).toContainText('Support is waiting for your reply on');
  await expect(page.getByTestId('my-requests-reply-needed-text').first()).toBeVisible();
  await page.getByTestId('my-requests-needs-reply-btn').click();

  await expect(page).toHaveURL(/needsReply=true/);
  await expect(page.getByTestId('my-requests-needs-reply-filter')).toBeVisible();
  await expect(page.getByTestId('my-requests-needs-reply-banner')).toHaveCount(0);
  const rows = page.getByTestId('my-requests-row');
  // The unfiltered list stays on screen until the narrowed one arrives, so this waits for the last row without the mark to go.
  await expect(rows.filter({ hasNot: page.getByTestId('my-requests-reply-needed-text') })).toHaveCount(0);
  await expect(rows.first()).toBeVisible();

  await page.getByTestId('my-requests-needs-reply-clear-btn').click();
  await expect(page).not.toHaveURL(/needsReply/);
  await expect(page.getByTestId('my-requests-needs-reply-banner')).toBeVisible();
});

test('sorting by priority puts the High request first', async ({ page }) => {
  await signInAs(page, users.otherRequester, '10.60.0.5');
  await page.goto('/my-requests');
  await page.getByTestId('filter-search-input').fill(tag);
  await expect(page.getByTestId('my-requests-row')).toHaveCount(2);

  await page.getByTestId('my-requests-sort-priority-btn').click();

  await expect(page.getByTestId('my-requests-row').first()).toContainText('High');
});
