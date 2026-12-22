import { Page, expect, test } from '@playwright/test';
import { users } from '../support/env';
import { signInAs } from '../support/session';

/** An Admin with a lot of decisions waiting has the longest top bar: five links and a "99+" badge. */
async function openAsBusyAdmin(page: Page, width: number, ip: string): Promise<void> {
  await page.route('**/api/approvals/summary', (route) => route.fulfill({ json: { canApprove: true, pendingCount: 1234, reminderAfterWorkingDays: 2 } }));
  await signInAs(page, users.admin, ip);
  await page.setViewportSize({ width, height: 800 });
  await page.goto('/dashboard');
  await expect(page.getByTestId('nav-pending-approvals-link-count')).toHaveText('99+');
  await page.evaluate(() => document.fonts.ready);
}

const overflowOf = (page: Page) =>
  page.evaluate(() => {
    const nav = document.querySelector('nav[aria-label="Primary navigation"]') as HTMLElement;
    return { nav: nav.scrollWidth - nav.clientWidth, page: document.documentElement.scrollWidth - window.innerWidth };
  });

test.describe('The top bar', () => {
  for (const [index, width] of [1024, 1100, 1280, 1366, 1536, 1920].entries()) {
    test(`fits ${width} px wide with every link and a "99+" badge, so there is no scrollbar`, async ({ page }) => {
      await openAsBusyAdmin(page, width, `10.105.81.${index + 1}`);

      expect(await overflowOf(page)).toEqual({ nav: 0, page: 0 });
      for (const id of ['nav-dashboard-link', 'nav-all-requests-link', 'nav-assignee-routing-link', 'nav-users-link', 'nav-pending-approvals-link', 'notifications-bell-btn', 'app-change-password-btn', 'app-logout-btn']) {
        await expect(page.getByTestId(id), id).toBeInViewport({ ratio: 1 });
      }
    });
  }

  for (const [index, width] of [900, 1024, 1280].entries()) {
    test(`${width} px wide: the key to change the password sits midway between the name and "Sign out"`, async ({ page }) => {
      await openAsBusyAdmin(page, width, `10.105.81.${30 + index}`);

      const key = (await page.getByTestId('app-change-password-btn').boundingBox())!;
      const logout = (await page.getByTestId('app-logout-btn').boundingBox())!;
      const person = (await page.locator('[data-testid="app-user-text"]').locator('xpath=ancestor::div[@title][1]').boundingBox())!;
      const gapBefore = key.x - (person.x + person.width);
      const gapAfter = logout.x - (key.x + key.width);

      expect(gapAfter).toBeGreaterThan(2);
      expect(Math.abs(gapBefore - gapAfter)).toBeLessThanOrEqual(1);
    });
  }

  test('keeps the name, the role and "Sign out" on a normal laptop screen', async ({ page }) => {
    await openAsBusyAdmin(page, 1280, '10.105.81.20');

    await expect(page.getByTestId('app-title-text')).toBeVisible();
    await expect(page.getByTestId('app-user-text')).toHaveText(/\S/);
    await expect(page.getByTestId('app-user-role-text')).toContainText('Admin');
    await expect(page.getByTestId('app-logout-btn')).toContainText('Sign out');
    expect((await page.getByTestId('app-logout-btn').boundingBox())!.width).toBeGreaterThan(90);
  });

  test('on a narrower screen the title, the name and the label step aside but stay available to screen readers, and the nav scrolls without a scrollbar', async ({ page }) => {
    await openAsBusyAdmin(page, 900, '10.105.81.21');

    expect((await page.getByTestId('app-user-text').boundingBox())!.width).toBeLessThanOrEqual(2);
    await expect(page.getByTestId('app-user-text')).toHaveText(/\S/);
    await expect(page.getByTestId('app-logout-btn')).toHaveAccessibleName(/Sign out/);
    await expect(page.locator('[data-testid="app-user-text"]').locator('xpath=ancestor::div[@title][1]')).toHaveAttribute('title', /\S/);
    const nav = page.getByRole('navigation', { name: 'Primary navigation' });
    expect(await nav.evaluate((element) => getComputedStyle(element).scrollbarWidth)).toBe('none');
    expect((await overflowOf(page)).page).toBe(0);
  });

  test('a phone never scrolls the whole page sideways', async ({ page }) => {
    await openAsBusyAdmin(page, 390, '10.105.81.22');

    expect((await overflowOf(page)).page).toBe(0);
    await expect(page.getByTestId('notifications-bell-btn')).toBeInViewport();
    await expect(page.getByTestId('app-logout-btn')).toBeInViewport();
  });
});
