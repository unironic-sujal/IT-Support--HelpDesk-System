import { expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { SubCategory } from '../support/data';
import { apiUrl, users } from '../support/env';
import { signInAs } from '../support/session';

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

test('a quick-start launcher opens the form with the sub-category chosen', async ({ page }) => {
  await signInAs(page, users.otherRequester, '10.60.0.4');
  await page.goto('/my-requests');

  await page.getByTestId('my-requests-quickstart-link').first().click();

  await expect(page).toHaveURL(/\/requests\/new\?subCategoryId=\d+/);
  await expect(page.getByTestId('new-request-priority-badge')).toBeVisible();
});

test('sorting by priority puts the High request first', async ({ page }) => {
  await signInAs(page, users.otherRequester, '10.60.0.5');
  await page.goto('/my-requests');
  await page.getByTestId('filter-search-input').fill(tag);
  await expect(page.getByTestId('my-requests-row')).toHaveCount(2);

  await page.getByTestId('my-requests-sort-priority-btn').click();

  await expect(page.getByTestId('my-requests-row').first()).toContainText('High');
});
