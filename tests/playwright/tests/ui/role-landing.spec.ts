import { expect, test } from '@playwright/test';
import { users } from '../support/env';

const cases = [
  { name: 'Assignee', user: users.assignee, landing: 'Assigned Requests' },
  { name: 'Admin', user: users.admin, landing: 'Dashboard' },
];

for (const item of cases) {
  test(`${item.name} lands on ${item.landing} and cannot open the Requester page`, async ({ page }) => {
    await page.goto('/login');
    await page.getByTestId('login-email-input').fill(item.user.email);
    await page.getByTestId('login-password-input').fill(item.user.password);
    await page.getByTestId('login-submit-btn').click();

    await expect(page.getByTestId('landing-title-text')).toHaveText(item.landing);

    await page.goto('/my-requests');
    await expect(page.getByTestId('landing-title-text')).toHaveText(item.landing);
  });
}