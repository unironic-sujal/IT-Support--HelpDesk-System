import { expect, test } from '@playwright/test';
import { users } from '../support/env';

const cases = [
  { name: 'Admin', user: users.admin, landing: 'Operations Dashboard' },
];

for (const item of cases) {
  test(`${item.name} lands on ${item.landing} and cannot open the Requester page`, async ({ page }) => {
    await page.goto('/login');
    await page.getByTestId('login-email-input').fill(item.user.email);
    await page.getByTestId('login-password-input').fill(item.user.password);
    await page.getByTestId('login-submit-btn').click();

    await expect(page.getByTestId('dashboard-title-text')).toHaveText(item.landing);

    await page.goto('/my-requests');
    await expect(page.getByTestId('dashboard-title-text')).toHaveText(item.landing);
  });
}

test('the Assignee lands on Assigned Requests and cannot open the Requester page', async ({ page }) => {
  await page.goto('/login');
  await page.getByTestId('login-email-input').fill(users.assignee.email);
  await page.getByTestId('login-password-input').fill(users.assignee.password);
  await page.getByTestId('login-submit-btn').click();

  await expect(page.getByTestId('assigned-requests-title-text')).toHaveText('Assigned Requests');

  await page.goto('/my-requests');
  await expect(page.getByTestId('assigned-requests-title-text')).toHaveText('Assigned Requests');
});
