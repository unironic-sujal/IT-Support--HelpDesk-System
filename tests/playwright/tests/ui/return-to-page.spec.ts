import { expect, test } from '@playwright/test';
import { users } from '../support/env';
import { raiseAssigned } from '../support/workflow';

test('a link to a request opened while signed out goes to that request after signing in', async ({ page, request }) => {
  const s = await raiseAssigned(request, '10.93.1');

  // Like the "View request" button in an email, opened in a tab that is not signed in.
  await page.goto(`/requests/${s.id}`);
  await expect(page).toHaveURL(/\/login\?returnUrl=%2Frequests%2F\d+/);

  await page.getByTestId('login-email-input').fill(users.requester.email);
  await page.getByTestId('login-password-input').fill(users.requester.password);
  await page.getByTestId('login-submit-btn').click();

  await expect(page).toHaveURL(new RegExp(`/requests/${s.id}$`));
  await expect(page.getByTestId('request-detail-reference-text')).toBeVisible();
});

test('a return address that points to another site is ignored', async ({ page }) => {
  await page.goto('/login?returnUrl=https%3A%2F%2Fevil.example%2F');

  await page.getByTestId('login-email-input').fill(users.requester.email);
  await page.getByTestId('login-password-input').fill(users.requester.password);
  await page.getByTestId('login-submit-btn').click();

  await expect(page).toHaveURL(/\/my-requests$/);
});
