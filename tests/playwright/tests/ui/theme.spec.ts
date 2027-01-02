import { Page, expect, test } from '@playwright/test';
import { faintText } from '../support/contrast';
import { users } from '../support/env';
import { signInAs } from '../support/session';

const toggle = (page: Page) => page.getByTestId('theme-toggle-btn');
const background = (page: Page) => page.evaluate(() => getComputedStyle(document.body).backgroundColor);

test.describe('Light and dark', () => {
  test('the switch in the top bar turns the app dark, a reload and another page keep it, and it turns back', async ({ page }) => {
    const errors: string[] = [];
    page.on('console', (message) => message.type() === 'error' && errors.push(message.text()));
    await signInAs(page, users.admin, '10.133.1.1');
    await page.goto('/dashboard');
    const light = await background(page);
    await expect(toggle(page)).toHaveAttribute('aria-checked', 'false');

    await toggle(page).click();

    await expect(page.locator('html')).toHaveClass(/dark/);
    await expect(toggle(page)).toHaveAttribute('aria-checked', 'true');
    expect(await background(page)).not.toBe(light);

    await page.reload();
    await expect(toggle(page)).toHaveAttribute('aria-checked', 'true');
    await page.goto('/admin/users');
    await expect(page.locator('html')).toHaveClass(/dark/);

    await toggle(page).click();
    await expect(page.locator('html')).not.toHaveClass(/dark/);
    expect(await background(page)).toBe(light);
    expect(errors, 'the content security policy allows all of it').toEqual([]);
  });

  test('the sign-in page has it too, it works from the keyboard, and the choice is still there after signing in', async ({ page }) => {
    await page.goto('/login');
    await toggle(page).focus();
    await page.keyboard.press('Space');
    await expect(page.getByRole('switch', { name: 'Dark mode' })).toBeChecked();

    await signInAs(page, users.assignee, '10.133.2.1');
    await page.goto('/assigned');

    await expect(toggle(page)).toHaveAttribute('aria-checked', 'true');
  });

  test('the page is dark before the app has started, so nobody sees a white flash', async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem('helpdesk.theme', 'dark'));
    await page.route(/\/main-.*\.js$/, (route) => route.abort());

    await page.goto('/login');

    await expect(page.locator('html')).toHaveClass(/dark/);
    expect(await background(page)).toBe('rgb(12, 10, 18)');
  });

  test('it follows the device until somebody chooses, and the choice wins from then on', async ({ page }) => {
    await page.emulateMedia({ colorScheme: 'dark' });
    await page.goto('/login');
    await expect(toggle(page)).toHaveAttribute('aria-checked', 'true');
    await page.emulateMedia({ colorScheme: 'light' });
    await expect(toggle(page)).toHaveAttribute('aria-checked', 'false');

    await toggle(page).click();
    await expect(toggle(page)).toHaveAttribute('aria-checked', 'true');
    await page.emulateMedia({ colorScheme: 'dark' });
    await page.emulateMedia({ colorScheme: 'light' });
    await expect(toggle(page)).toHaveAttribute('aria-checked', 'true');
  });

  test('another open tab changes with it, and quick presses end on the right theme', async ({ page, context }) => {
    const other = await context.newPage();
    await other.goto('/login');
    await page.goto('/login');

    await toggle(page).click();
    await expect(toggle(other)).toHaveAttribute('aria-checked', 'true');

    for (let press = 0; press < 4; press++) {
      await toggle(page).click();
    }
    await expect(toggle(page)).toHaveAttribute('aria-checked', 'true');
    await expect(page.locator('html')).toHaveClass(/dark/);
    await expect(toggle(other)).toHaveAttribute('aria-checked', 'true');
  });

  test('all text can be read in the dark, on the main screens and in a dialog', async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem('helpdesk.theme', 'dark'));
    const check = async (where: string) => {
      await page.waitForLoadState('networkidle');
      await page.waitForTimeout(300);
      expect(await faintText(page), where).toEqual([]);
    };

    await page.goto('/login');
    await check('/login');
    await signInAs(page, users.admin, '10.133.3.1');
    for (const path of ['/dashboard', '/dashboard/trends', '/admin/requests', '/admin/routing', '/admin/audit', '/admin/sign-ins', '/approvals', '/admin/users']) {
      await page.goto(path);
      await expect(toggle(page)).toBeVisible();
      await check(path);
    }
    await page.getByTestId('users-create-btn').click();
    await check('the dialog for a new user');
    await page.goto('/admin/routing');
    await page.getByTestId('routing-edit-btn').first().click();
    await check('the panel for the routing of an Assignee');
  });
});
