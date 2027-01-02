import { expect, test } from '@playwright/test';
import { readFile } from 'node:fs/promises';
import { apiUrl, users } from '../support/env';
import { signInAs, useOwnClientAddress } from '../support/session';

const run = Date.now().toString(36);

test.describe('Admin sign-in history screen', () => {
  test('a wrong sign-in on the page shows up for the Admin, who searches, filters, exports and clears', async ({ page, browser }) => {
    const stranger = `screen.${run}@example.com`;
    const visitor = await (await browser.newContext()).newPage();
    await useOwnClientAddress(visitor, '10.150.20.9');
    await visitor.goto('/login');
    await visitor.getByTestId('login-email-input').fill(stranger);
    await visitor.getByTestId('login-password-input').fill('Guessed_Pass_1!');
    await visitor.getByTestId('login-submit-btn').click();
    await expect(visitor.getByText("We couldn't sign you in.", { exact: false })).toBeVisible();
    await visitor.context().close();

    await signInAs(page, users.admin, '10.150.20.1');
    await page.goto('/dashboard');
    await page.getByTestId('nav-users-link').click();
    await page.getByTestId('system-tab-signins-link').click();

    await expect(page).toHaveURL(/\/admin\/sign-ins/);
    await expect(page.getByTestId('system-tab-signins-link')).toHaveAttribute('aria-current', 'page');
    await expect(page.getByTestId('nav-users-link')).toHaveAttribute('aria-current', 'page');
    await expect(page.getByTestId('signins-row').first()).toBeVisible();

    await page.getByTestId('signins-search-input').fill(stranger);
    const row = page.getByTestId('signins-row');
    await expect(row).toHaveCount(1);
    await expect(row.getByTestId('signins-name-text')).toHaveText('No account');
    await expect(row.getByTestId('signins-email-text')).toHaveText(stranger);
    await expect(row.getByTestId('signins-result-text')).toHaveText('No such account');
    await expect(row.getByTestId('signins-ip-text')).toHaveText('10.150.20.9');
    await expect(row.getByTestId('signins-device-text')).toContainText('Chrome on');

    await page.getByTestId('signins-result-select').selectOption('Failed');
    await expect(page).toHaveURL(/result=Failed/);
    await expect(row).toHaveCount(1);

    const [download] = await Promise.all([page.waitForEvent('download'), page.getByTestId('signins-export-btn').click()]);
    expect(download.suggestedFilename()).toMatch(/^sign-in-history-\d{8}-\d{4}\.csv$/);
    expect(await readFile((await download.path())!, 'utf8')).toContain(`"UnknownAccount",,"${stranger}","10.150.20.9"`);
    await expect(page.getByText('Saved 1 line.')).toBeVisible();

    await page.getByTestId('signins-result-select').selectOption('SignedIn');
    await expect(page.getByTestId('signins-empty-card')).toContainText('No sign-ins match');
    await page.getByTestId('signins-empty-clear-btn').click();
    await expect(page.getByTestId('signins-search-input')).toHaveValue('');
    await expect(row.first()).toBeVisible();
  });

  test('a link with a filter opens the history narrowed, and a reload keeps it', async ({ page, request }) => {
    const email = `link.${run}@example.com`;
    await request.post(`${apiUrl}/api/auth/login`, { data: { email, password: 'Guessed_Pass_1!' }, headers: { 'X-Forwarded-For': '10.150.21.9' } });
    await signInAs(page, users.admin, '10.150.21.1');

    await page.goto(`/admin/sign-ins?result=UnknownAccount&search=${email}`);
    await expect(page.getByTestId('signins-result-select')).toHaveValue('UnknownAccount');
    await expect(page.getByTestId('signins-row')).toHaveCount(1);

    await page.reload();
    await expect(page.getByTestId('signins-search-input')).toHaveValue(email);
    await expect(page.getByTestId('signins-row')).toHaveCount(1);
  });

  test('a Requester cannot open it', async ({ page }) => {
    await signInAs(page, users.requester, '10.150.22.1');
    await page.goto('/admin/sign-ins');

    await expect(page).not.toHaveURL(/\/admin\/sign-ins/);
    await expect(page.getByTestId('signins-title-text')).toHaveCount(0);
  });
});
