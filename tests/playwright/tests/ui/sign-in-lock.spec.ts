import { expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, signInRefused, users } from '../support/env';
import { bodyOf, waitForMailTo } from '../support/mail';
import { useOwnClientAddress } from '../support/session';

/**
 * A locked account, as its owner meets it: the sign-in page never says that the account is locked or how locking works, and the email
 * tells the owner what happened and leads to the way back in. The test makes its own account and locks only that one.
 */
const run = Date.now().toString(36);

test('the sign-in page does not give a lock away, and the email leads its owner to a password reset', async ({ page, request }) => {
  const email = `lock.ui.${run}@helpdesk.local`;
  const password = 'First_Pass_1!';
  const created = await request.post(`${apiUrl}/api/admin/users`, {
    headers: bearer(await loginAs(request, users.admin, '10.122.1.1')),
    data: {
      fullName: `Lock Ui ${run}`,
      email,
      role: 'Requester',
      department: 'Testing',
      reportingManagerId: null,
      password,
      isActive: true,
    },
  });
  expect(created.status(), await created.text()).toBe(201);
  await useOwnClientAddress(page, '10.122.1.2');

  const signIn = async (address: string, secret: string) => {
    await page.getByTestId('login-email-input').fill(address);
    await page.getByTestId('login-password-input').fill(secret);
    const answered = page.waitForResponse((response) => response.url().endsWith('/api/auth/login'));
    await page.getByTestId('login-submit-btn').click();
    expect((await answered).status()).toBe(401);
    await expect(page.getByTestId('login-error-text')).toHaveText(signInRefused);
  };

  await page.goto('/login');
  await expect(page.getByTestId('login-card')).not.toContainText(/locked|accounts lock|attempts|minutes/i);

  await signIn(`nobody.${run}@helpdesk.local`, 'Wrong_Pass_1!');
  for (let attempt = 1; attempt <= 5; attempt++) {
    await signIn(email, 'Wrong_Pass_1!');
  }
  await signIn(email, password);
  await expect(page.getByTestId('login-card')).not.toContainText(/locked|minutes/i);

  const [mail] = await waitForMailTo(request, email, 'Your HelpDesk account is locked');
  const link = /href="([^"]+)"/.exec(await bodyOf(request, mail))?.[1];
  expect(link).toBeTruthy();
  await page.goto(new URL(link as string).pathname);
  await expect(page.getByTestId('forgot-password-title-text')).toHaveText('Forgot your password?');
});
