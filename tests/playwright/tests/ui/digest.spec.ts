import { expect, test } from '@playwright/test';
import { users } from '../support/env';
import { signInAs } from '../support/session';

test.describe('Digest on the Trends page', () => {
  test('the Admin asks for a digest, reads it, and opens the numbers it was made from', async ({ page }) => {
    await signInAs(page, users.admin, '10.106.130.9');
    await page.goto('/dashboard/trends');

    await expect(page.getByTestId('digest-card')).toBeVisible();
    await expect(page.getByTestId('digest-result')).toHaveCount(0);
    await expect(page.getByTestId('digest-days-7-btn')).toHaveAttribute('aria-pressed', 'true');

    await page.getByTestId('digest-write-btn').click();

    await expect(page.getByTestId('digest-result')).toBeVisible();
    await expect(page.getByTestId('digest-headline-text')).not.toBeEmpty();
    await expect(page.getByTestId('digest-label-text')).toContainText('digest');
    await expect(page.getByTestId('digest-generated-text')).toContainText('Last 7 days');

    // The numbers are the proof: hidden until asked for, and the same ones the words were made from.
    await expect(page.getByTestId('digest-numbers')).toHaveCount(0);
    await page.getByTestId('digest-numbers-toggle-btn').click();
    await expect(page.getByTestId('digest-numbers')).toBeVisible();
    await expect(page.getByTestId('digest-number-label-text').first()).toHaveText('Period');
    await expect(page.getByTestId('digest-number-value-text').first()).toHaveText('the last 7 days');
    await expect(page.getByTestId('digest-number-label-text').filter({ hasText: /^\s*Raised in the period\s*$/ })).toHaveCount(1);
    await page.getByTestId('digest-numbers-toggle-btn').click();
    await expect(page.getByTestId('digest-numbers')).toHaveCount(0);
  });

  test('another period is another digest, and the one on screen goes when the period changes', async ({ page }) => {
    await signInAs(page, users.admin, '10.106.131.9');
    await page.goto('/dashboard/trends');

    await page.getByTestId('digest-write-btn').click();
    await expect(page.getByTestId('digest-result')).toBeVisible();

    await page.getByTestId('digest-days-30-btn').click();
    await expect(page.getByTestId('digest-result')).toHaveCount(0);
    await expect(page.getByTestId('digest-days-30-btn')).toHaveAttribute('aria-pressed', 'true');

    await page.getByTestId('digest-write-btn').click();
    await expect(page.getByTestId('digest-generated-text')).toContainText('Last 30 days');
  });

  test('a digest that cannot be written says so, leaves the page as it is, and can be tried again', async ({ page }) => {
    await signInAs(page, users.admin, '10.106.132.9');
    await page.route('**/reports/digest*', (route) =>
      route.fulfill({ status: 500, contentType: 'application/json', body: JSON.stringify({ status: 500, title: 'Error', traceId: 't' }) }),
    );
    await page.goto('/dashboard/trends');

    await page.getByTestId('digest-write-btn').click();

    await expect(page.getByTestId('digest-error-text')).toContainText('could not be written');
    await expect(page.getByTestId('dashboard-trends')).toBeVisible();

    await page.unroute('**/reports/digest*');
    await page.getByTestId('digest-retry-btn').click();
    await expect(page.getByTestId('digest-result')).toBeVisible();
    await expect(page.getByTestId('digest-error')).toHaveCount(0);
  });

  test('the line of AI figures counts the digests that were written', async ({ page }) => {
    await signInAs(page, users.admin, '10.106.133.9');
    await page.goto('/dashboard/trends');
    await page.getByTestId('digest-write-btn').click();
    await expect(page.getByTestId('digest-result')).toBeVisible();

    await page.reload();

    await expect(page.getByTestId('dashboard-ai-usage-text')).toContainText(/\d+ digests?/);
  });

  test('an Assignee never gets to the Trends page, so never to the digest', async ({ page }) => {
    await signInAs(page, users.assignee, '10.106.134.9');

    await page.goto('/dashboard/trends');

    await expect(page.getByTestId('digest-card')).toHaveCount(0);
    await expect(page.getByTestId('digest-write-btn')).toHaveCount(0);
  });
});
