import { APIRequestContext, Page, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, users } from '../support/env';
import { signInAs, useOwnClientAddress } from '../support/session';

/** A first password is only for the first sign-in. These tests make their own accounts and never change a seeded one. */
const run = Date.now().toString(36);
const first = 'First_Pass_1!';
const mine = 'Mine_Pass_2@';
const other = 'Other_Pass_3#';
let counter = 0;

async function makePerson(request: APIRequestContext, ip: string): Promise<{ id: number; email: string; fullName: string }> {
  const admin = bearer(await loginAs(request, users.admin, ip));
  const email = `pwui.${run}.${++counter}@helpdesk.local`;
  const fullName = `Pw Ui ${run} ${counter}`;
  const response = await request.post(`${apiUrl}/api/admin/users`, {
    headers: admin,
    data: { fullName, email, role: 'Requester', department: 'Testing', reportingManagerId: null, password: first, isActive: true },
  });
  expect(response.status(), await response.text()).toBe(201);
  return { id: ((await response.json()) as { id: number }).id, email, fullName };
}

const signIn = (request: APIRequestContext, email: string, password: string, ip: string) =>
  request.post(`${apiUrl}/api/auth/login`, { data: { email, password }, headers: { 'X-Forwarded-For': ip } });

async function fillForm(page: Page, current: string, next: string, again: string): Promise<void> {
  await page.getByTestId('password-change-current-input').fill(current);
  await page.getByTestId('password-change-new-input').fill(next);
  await page.getByTestId('password-change-confirm-input').fill(again);
}

async function loginThroughThePage(page: Page, email: string, password: string): Promise<void> {
  await page.getByTestId('login-email-input').fill(email);
  await page.getByTestId('login-password-input').fill(password);
  await page.getByTestId('login-submit-btn').click();
}

test.describe('The first sign-in with a password an Admin chose', () => {
  test('goes straight to "Set a new password", cannot be skipped, and lands on the usual page once it is set', async ({
    page,
    request,
  }) => {
    const person = await makePerson(request, '10.109.30.1');
    await useOwnClientAddress(page, '10.109.30.9');

    await page.goto('/login');
    await loginThroughThePage(page, person.email, first);

    await expect(page).toHaveURL(/\/set-password$/);
    await expect(page.getByTestId('set-password-title-text')).toHaveText('Set a new password');
    await expect(page.getByTestId('app-toolbar')).toHaveCount(0);

    // Every other page sends the person back here.
    await page.goto('/my-requests');
    await expect(page).toHaveURL(/\/set-password/);
    await page.goto('/requests/new');
    await expect(page).toHaveURL(/\/set-password/);
    await page.goto('/login');
    await expect(page).toHaveURL(/\/set-password/);

    // The form checks as the person types.
    await fillForm(page, first, 'weakpass', 'weakpass');
    await page.getByTestId('password-change-submit-btn').click();
    await expect(page.getByTestId('set-password-card')).toContainText('Password needs an upper case letter.');

    await fillForm(page, first, mine, other);
    await expect(page.getByTestId('set-password-card')).toContainText('The two passwords do not match.');

    await fillForm(page, first, first, first);
    await expect(page.getByTestId('set-password-card')).toContainText('Choose a password that is different from your current one.');

    await fillForm(page, first, mine, mine);
    await expect(page.getByTestId('password-change-rule').locator('li.text-success')).toHaveCount(5);
    await page.getByTestId('password-change-submit-btn').click();

    await expect(page).toHaveURL(/\/my-requests$/);
    await expect(page.getByTestId('my-requests-title-text')).toBeVisible();
    await expect(page.getByTestId('toast-text').filter({ hasText: 'Your password is set.' })).toBeVisible();
    await page.reload();
    await expect(page.getByTestId('my-requests-title-text')).toBeVisible();

    expect((await signIn(request, person.email, first, '10.109.30.2')).status()).toBe(401);
    const again = await signIn(request, person.email, mine, '10.109.30.3');
    expect(again.status()).toBe(200);
    expect((await again.json()).user.mustChangePassword).toBe(false);
  });

  test('a wrong current password is shown under its field and the person stays on the screen', async ({ page, request }) => {
    const person = await makePerson(request, '10.109.31.1');
    await useOwnClientAddress(page, '10.109.31.9');
    await signInAs(page, { email: person.email, password: first }, '10.109.31.2');
    await page.goto('/my-requests');
    await expect(page).toHaveURL(/\/set-password/);

    await fillForm(page, 'Wrong_Pass_9!', mine, mine);
    await page.getByTestId('password-change-submit-btn').click();

    await expect(page.getByTestId('set-password-card')).toContainText('The current password is not correct.');
    await expect(page).toHaveURL(/\/set-password/);
  });

  test('after the page the person wanted, the new password leads back to it', async ({ page, request }) => {
    const person = await makePerson(request, '10.109.32.1');
    await useOwnClientAddress(page, '10.109.32.9');

    await page.goto('/login?returnUrl=%2Frequests%2Fnew');
    await loginThroughThePage(page, person.email, first);
    await expect(page).toHaveURL(/\/set-password\?returnUrl=%2Frequests%2Fnew$/);

    await fillForm(page, first, mine, mine);
    await page.getByTestId('password-change-submit-btn').click();

    await expect(page).toHaveURL(/\/requests\/new/);
  });

  test('"Sign out" on that screen ends the session on the server as well', async ({ page, request }) => {
    const person = await makePerson(request, '10.109.33.1');
    await signInAs(page, { email: person.email, password: first }, '10.109.33.2');
    await page.goto('/my-requests');
    await expect(page).toHaveURL(/\/set-password/);
    const token = await page.evaluate(
      () => (JSON.parse(sessionStorage.getItem('helpdesk.session')!) as { accessToken: string }).accessToken,
    );
    expect((await request.get(`${apiUrl}/api/auth/me`, { headers: bearer(token) })).status()).toBe(200);

    await page.getByTestId('set-password-signout-btn').click();

    await expect(page.getByTestId('login-submit-btn')).toBeVisible();
    await expect.poll(async () => (await request.get(`${apiUrl}/api/auth/me`, { headers: bearer(token) })).status()).toBe(401);
  });
});

test.describe('Changing your own password later', () => {
  test('anyone can do it from the top bar, stays signed in, and other sessions end', async ({ page, request }) => {
    const person = await makePerson(request, '10.109.34.1');
    await useOwnClientAddress(page, '10.109.34.9');
    const firstSession = await signIn(request, person.email, first, '10.109.34.2');
    const settled = await (
      await request.post(`${apiUrl}/api/auth/change-password`, {
        headers: { ...bearer((await firstSession.json()).accessToken), 'X-Forwarded-For': '10.109.34.3' },
        data: { currentPassword: first, newPassword: mine },
      })
    ).json();
    const elsewhere = (await (await signIn(request, person.email, mine, '10.109.34.4')).json()).accessToken as string;
    await signInAs(page, { email: person.email, password: mine }, '10.109.34.5');
    expect(settled.user.mustChangePassword).toBe(false);

    await page.goto('/my-requests');
    await expect(page.getByTestId('my-requests-title-text')).toBeVisible();
    await page.getByTestId('app-change-password-btn').click();
    await expect(page.getByTestId('change-password-title-text')).toHaveText('Change password');

    await fillForm(page, mine, other, other);
    await page.getByTestId('password-change-submit-btn').click();

    await expect(page.getByTestId('change-password-dialog')).toHaveCount(0);
    await expect(page.getByTestId('toast-text').filter({ hasText: 'Your password was changed.' })).toBeVisible();
    await page.getByTestId('nav-my-requests-link').click();
    await expect(page.getByTestId('my-requests-title-text')).toBeVisible();

    expect((await request.get(`${apiUrl}/api/auth/me`, { headers: bearer(elsewhere) })).status()).toBe(401);
    expect((await signIn(request, person.email, mine, '10.109.34.6')).status()).toBe(401);
    expect((await signIn(request, person.email, other, '10.109.34.7')).status()).toBe(200);
  });

  test('the dialog can be cancelled and leaves everything as it was', async ({ page }) => {
    await signInAs(page, users.requester, '10.109.35.1');
    await page.goto('/my-requests');

    await page.getByTestId('app-change-password-btn').click();
    await expect(page.getByTestId('change-password-dialog')).toBeVisible();
    await page.getByTestId('password-change-cancel-btn').click();
    await expect(page.getByTestId('change-password-dialog')).toHaveCount(0);

    await page.getByTestId('app-change-password-btn').click();
    await expect(page.getByTestId('change-password-dialog')).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(page.getByTestId('change-password-dialog')).toHaveCount(0);
  });
});

test.describe('The Admin side', () => {
  test('the Users list marks a person who has not chosen a password yet, until they have', async ({ page, request }) => {
    const person = await makePerson(request, '10.109.36.1');
    await signInAs(page, users.admin, '10.109.36.2');
    await page.goto('/admin/users');
    await page.getByTestId('users-search-input').fill(person.email);
    const row = page.getByTestId('users-row');
    await expect(row).toHaveCount(1);
    await expect(row.getByTestId('users-must-change-text')).toHaveText('Has not chosen a password yet');
    await expect(row.getByTestId('users-status-text')).toHaveText('Active');

    const token = (await (await signIn(request, person.email, first, '10.109.36.3')).json()).accessToken as string;
    await request.post(`${apiUrl}/api/auth/change-password`, {
      headers: { ...bearer(token), 'X-Forwarded-For': '10.109.36.4' },
      data: { currentPassword: first, newPassword: mine },
    });
    await page.reload();
    await page.getByTestId('users-search-input').fill(person.email);
    await expect(page.getByTestId('users-row')).toHaveCount(1);
    await expect(page.getByTestId('users-must-change-text')).toHaveCount(0);
  });

  test('a temporary password set from the edit dialog asks the person for their own at the next sign-in', async ({ page, request }) => {
    const person = await makePerson(request, '10.109.37.1');
    const token = (await (await signIn(request, person.email, first, '10.109.37.2')).json()).accessToken as string;
    await request.post(`${apiUrl}/api/auth/change-password`, {
      headers: { ...bearer(token), 'X-Forwarded-For': '10.109.37.3' },
      data: { currentPassword: first, newPassword: mine },
    });

    await signInAs(page, users.admin, '10.109.37.4');
    await page.goto('/admin/users');
    await page.getByTestId('users-search-input').fill(person.email);
    await expect(page.getByTestId('users-row')).toHaveCount(1);
    await page.getByTestId('users-edit-btn').click();
    await page.getByTestId('user-form-set-password-btn').click();
    await expect(page.getByTestId('user-password-dialog')).toContainText('signs them out wherever they are signed in');
    await expect(page.getByTestId('user-password-dialog')).toContainText('They choose their own password the next time they sign in.');
    await page.getByTestId('user-password-input').fill(other);
    await page.getByTestId('user-password-submit-btn').click();
    await expect(page.getByTestId('user-password-dialog')).toHaveCount(0);

    const temporary = await signIn(request, person.email, other, '10.109.37.5');
    expect((await temporary.json()).user.mustChangePassword).toBe(true);
  });
});
