import { APIRequestContext, Page, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, users, webUrl } from '../support/env';
import { bodyOf, mailsWith, resetTokenIn, waitForMailTo } from '../support/mail';
import { signInAs, useOwnClientAddress } from '../support/session';

/**
 * "I forgot my password", through the screens: the link on the sign-in page, asking for the email, and choosing a password from the
 * link in it. These tests make their own accounts and never change a seeded one. Every test gives the page a client address of its own
 * (see useOwnClientAddress), because asking for and using a link share 5 calls a minute per address.
 */
const run = Date.now().toString(36);
const subject = 'Reset your HelpDesk password';
const first = 'First_Pass_1!';
const mine = 'Mine_Pass_2@';
const other = 'Other_Pass_3#';
let counter = 0;

async function makePerson(request: APIRequestContext, ip: string): Promise<{ id: number; email: string }> {
  const admin = bearer(await loginAs(request, users.admin, ip));
  const email = `pwui.${run}.r${++counter}@helpdesk.local`;
  const response = await request.post(`${apiUrl}/api/admin/users`, {
    headers: admin,
    data: {
      fullName: `Pw Reset ${run} ${counter}`,
      email,
      role: 'Requester',
      department: 'Testing',
      reportingManagerId: null,
      password: first,
      isActive: true,
    },
  });
  expect(response.status(), await response.text()).toBe(201);
  return { id: ((await response.json()) as { id: number }).id, email };
}

/** The token in the email that was sent to this address. */
async function tokenSentTo(request: APIRequestContext, email: string): Promise<string> {
  const [mail] = await waitForMailTo(request, email, subject);
  return resetTokenIn(await bodyOf(request, mail));
}

const linkFor = (token: string) => `${webUrl}/reset-password#token=${token}`;

async function askFromThePage(page: Page, email: string): Promise<void> {
  await page.getByTestId('forgot-password-email-input').fill(email);
  await page.getByTestId('forgot-password-submit-btn').click();
  await expect(page.getByTestId('forgot-password-sent-text')).toBeVisible();
}

async function fillNewPassword(page: Page, password: string, again: string): Promise<void> {
  await page.getByTestId('reset-password-new-input').fill(password);
  await page.getByTestId('reset-password-confirm-input').fill(again);
}

test.describe('Asking for a link', () => {
  test('the sign-in page links to it, and the page says the same thing whether or not the address has an account', async ({
    page,
    request,
  }) => {
    const person = await makePerson(request, '10.111.1.1');
    await useOwnClientAddress(page, '10.111.1.9');

    await page.goto('/login');
    await expect(page.getByTestId('login-forgot-link')).toHaveText('Forgot your password?');
    await page.getByTestId('login-forgot-link').click();
    await expect(page).toHaveURL(/\/forgot-password$/);
    await expect(page.getByTestId('forgot-password-title-text')).toHaveText('Forgot your password?');

    // Something that is not an address is refused in the page, before anything is sent.
    await page.getByTestId('forgot-password-email-input').fill('not-an-address');
    await page.getByTestId('forgot-password-submit-btn').click();
    await expect(page.getByTestId('forgot-password-card')).toContainText('Enter a valid email address.');
    await expect(page.getByTestId('forgot-password-sent-text')).toHaveCount(0);

    const nobody = `nobody.${run}@helpdesk.local`;
    await askFromThePage(page, nobody);
    const unknownText = (await page.getByTestId('forgot-password-sent-text').innerText()).replace(nobody, 'ADDRESS');

    await page.getByTestId('forgot-password-again-btn').click();
    await askFromThePage(page, person.email);
    const knownText = (await page.getByTestId('forgot-password-sent-text').innerText()).replace(person.email, 'ADDRESS');

    expect(knownText).toBe(unknownText);
    expect(knownText).toContain('If an account uses');

    // Only the address that has an account was emailed.
    await waitForMailTo(request, person.email, subject);
    expect(await mailsWith(request, nobody, subject)).toHaveLength(0);

    await page.getByTestId('forgot-password-back-link').click();
    await expect(page).toHaveURL(/\/login$/);
  });

  test('is not shown to someone who is signed in', async ({ page }) => {
    await signInAs(page, users.requester, '10.111.2.1');

    await page.goto('/forgot-password');
    await expect(page).toHaveURL(/\/my-requests$/);
    await page.goto('/reset-password');
    await expect(page).toHaveURL(/\/my-requests$/);
  });
});

test.describe('Choosing a password from the link in the email', () => {
  test('ask, open the link, choose a password, and sign in with it; the token never stays in the address bar', async ({
    page,
    request,
  }) => {
    const person = await makePerson(request, '10.111.3.1');
    await useOwnClientAddress(page, '10.111.3.9');

    await page.goto('/forgot-password');
    await askFromThePage(page, person.email);
    const token = await tokenSentTo(request, person.email);

    await page.goto(linkFor(token));
    await expect(page.getByTestId('reset-password-title-text')).toHaveText('Choose a new password');
    await expect(page.getByTestId('reset-password-link-problem')).toHaveCount(0);
    expect(page.url()).toBe(`${webUrl}/reset-password`);
    expect(page.url()).not.toContain(token);

    // The form checks as the person types.
    await fillNewPassword(page, 'weakpass', 'weakpass');
    await page.getByTestId('reset-password-submit-btn').click();
    await expect(page.getByTestId('reset-password-card')).toContainText('Password needs an upper case letter.');

    await fillNewPassword(page, mine, other);
    await expect(page.getByTestId('reset-password-card')).toContainText('The two passwords do not match.');

    await fillNewPassword(page, mine, mine);
    await expect(page.getByTestId('reset-password-rule').locator('li.text-success')).toHaveCount(5);
    await page.getByTestId('reset-password-toggle-btn').click();
    await expect(page.getByTestId('reset-password-new-input')).toHaveAttribute('type', 'text');
    await page.getByTestId('reset-password-submit-btn').click();

    await expect(page).toHaveURL(/\/login$/);
    await expect(page.getByTestId('toast-text').filter({ hasText: 'Your password was changed. Sign in with it.' })).toBeVisible();

    // The old password is gone; the new one signs in, straight to the usual page (the first-password flag is cleared too).
    await page.getByTestId('login-email-input').fill(person.email);
    await page.getByTestId('login-password-input').fill(first);
    await page.getByTestId('login-submit-btn').click();
    await expect(page.getByTestId('login-error-text')).toHaveText('Invalid email or password.');

    await page.getByTestId('login-password-input').fill(mine);
    await page.getByTestId('login-submit-btn').click();
    await expect(page).toHaveURL(/\/my-requests$/);
    await expect(page.getByTestId('my-requests-title-text')).toBeVisible();
  });

  test('a link that was already used says so and offers a new one', async ({ page, request }) => {
    const person = await makePerson(request, '10.111.4.1');
    await useOwnClientAddress(page, '10.111.4.9');
    expect(
      (
        await request.post(`${apiUrl}/api/auth/forgot-password`, {
          data: { email: person.email },
          headers: { 'X-Forwarded-For': '10.111.4.2' },
        })
      ).status(),
    ).toBe(202);
    const token = await tokenSentTo(request, person.email);
    const used = await request.post(`${apiUrl}/api/auth/reset-password`, {
      data: { token, newPassword: mine },
      headers: { 'X-Forwarded-For': '10.111.4.2' },
    });
    expect(used.status()).toBe(204);

    await page.goto(linkFor(token));
    await fillNewPassword(page, other, other);
    await page.getByTestId('reset-password-submit-btn').click();

    await expect(page.getByTestId('reset-password-link-problem-text')).toContainText('This link has expired or has already been used.');
    await expect(page.getByTestId('reset-password-form')).toHaveCount(0);

    await page.getByTestId('reset-password-new-link-btn').click();
    await expect(page).toHaveURL(/\/forgot-password$/);
  });

  test('a link with no token, or one that is not a real token, cannot be used', async ({ page }) => {
    await page.goto('/reset-password');
    await expect(page.getByTestId('reset-password-link-problem-text')).toContainText('This link is not complete.');
    await expect(page.getByTestId('reset-password-form')).toHaveCount(0);

    await page.goto('/reset-password#token=<script>alert(1)</script>');
    await expect(page.getByTestId('reset-password-link-problem-text')).toContainText('This link is not complete.');

    await page.getByTestId('reset-password-back-link').click();
    await expect(page).toHaveURL(/\/login$/);
  });

  test('an invented token gets the same answer as a used one', async ({ page }) => {
    await useOwnClientAddress(page, '10.111.5.9');

    await page.goto(linkFor('x'.repeat(43)));
    await fillNewPassword(page, mine, mine);
    await page.getByTestId('reset-password-submit-btn').click();

    await expect(page.getByTestId('reset-password-link-problem-text')).toContainText('This link has expired or has already been used.');
  });
});
