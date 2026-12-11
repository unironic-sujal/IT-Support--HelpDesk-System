import { expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { validHardwareRequest } from '../support/data';
import { apiUrl } from '../support/env';
import { signInAs } from '../support/session';
import { users } from '../support/env';

test('a Requester signs in, raises a Hardware request, sees it listed and signs out', async ({ page }) => {
  const title = `Laptop will not boot ${Date.now()}`;

  await page.goto('/');
  await expect(page.getByTestId('login-submit-btn')).toBeVisible();

  await page.getByTestId('login-email-input').fill(users.requester.email);
  await page.getByTestId('login-password-input').fill(users.requester.password);
  await page.getByTestId('login-submit-btn').click();
  await expect(page.getByTestId('app-user-text')).toContainText('Ravi Requester');

  await page.getByTestId('my-requests-new-btn').click();
  await page.getByTestId('new-request-subcategory-select').click();
  await page.getByRole('option', { name: 'Hardware', exact: true }).click();
  await expect(page.getByTestId('new-request-priority-badge')).toContainText('Medium');
  await expect(page.getByTestId('new-request-asset-tag-input')).toBeVisible();

  await page.getByTestId('new-request-title-input').fill(title);
  await page.getByTestId('new-request-description-input').fill('It shows a black screen after the update.');
  await page.getByTestId('new-request-asset-tag-input').fill('LT-0042');
  await page.getByTestId('new-request-device-type-select').click();
  await page.getByRole('option', { name: 'Laptop', exact: true }).click();
  await page.getByTestId('new-request-submit-btn').click();

  await expect(page.getByTestId('request-detail-reference-text')).toHaveText(/^IT-[0-9]{6}$/);
  await expect(page.getByTestId('request-detail-title-text')).toHaveText(title);
  await expect(page.getByTestId('request-priority-badge')).toHaveText('Medium');
  await expect(page.getByTestId('request-status-badge')).toHaveText('New');
  await expect(page.getByTestId('request-history-item')).toHaveCount(1);
  await expect(page.getByTestId('request-history-item')).toContainText('Request created');

  await page.getByTestId('request-detail-back-link').click();
  const row = page.getByTestId('my-requests-row').filter({ hasText: title });
  await expect(row).toBeVisible();
  await expect(row).toContainText('Medium');
  await expect(row).toContainText('New');

  await page.getByTestId('app-logout-btn').click();
  await expect(page.getByTestId('login-submit-btn')).toBeVisible();
  await page.goBack();
  await expect(page.getByTestId('login-submit-btn')).toBeVisible();
});

test('the outage sub-category defaults to High and hides the hardware fields', async ({ page }) => {
  await signInAs(page, users.requester, '10.40.0.1');

  await page.goto('/requests/new');
  await page.getByTestId('new-request-subcategory-select').click();
  await page.getByRole('option', { name: 'Server / Network Outage', exact: true }).click();

  await expect(page.getByTestId('new-request-priority-badge')).toContainText('High');
  await expect(page.getByTestId('new-request-asset-tag-input')).toHaveCount(0);
  await expect(page.getByTestId('new-request-device-type-select')).toHaveCount(0);
});

test('shows the client error first and then the API error for a blank title', async ({ page }) => {
  await signInAs(page, users.requester, '10.40.0.2');

  await page.goto('/requests/new');
  await page.getByTestId('new-request-subcategory-select').click();
  await page.getByRole('option', { name: 'Server / Network Outage', exact: true }).click();
  await page.getByTestId('new-request-submit-btn').click();
  await expect(page.getByText('Title is required.')).toBeVisible();

  await page.getByTestId('new-request-title-input').fill('     ');
  await page.getByTestId('new-request-description-input').fill('Nobody in the office can send mail.');
  await page.getByTestId('new-request-submit-btn').click();
  await expect(page.getByText('Title is required.')).toBeVisible();
});

test('an invalid token sends the user back to the login page with a message', async ({ page }) => {
  await signInAs(page, users.requester, '10.40.0.3', 'broken');

  await page.goto('/my-requests');

  await expect(page.getByTestId('login-submit-btn')).toBeVisible();
  await expect(page.getByTestId('login-error-text')).toContainText('session expired');
});

test('a request that belongs to someone else is shown as not found', async ({ page, request }) => {
  const token = await loginAs(request, users.requester, '10.40.0.5');
  const created = await (
    await request.post(`${apiUrl}/api/requests`, { headers: bearer(token), data: validHardwareRequest('Not yours') })
  ).json();
  await signInAs(page, users.otherRequester, '10.40.0.4');

  await page.goto(`/requests/${created.id}`);

  await expect(page.getByTestId('request-detail-not-found-text')).toBeVisible();
});