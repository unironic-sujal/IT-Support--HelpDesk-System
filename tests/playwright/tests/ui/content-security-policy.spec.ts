import { Page, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { SubCategory } from '../support/data';
import { apiUrl, users } from '../support/env';
import { signInAs } from '../support/session';

/** Records every Content-Security-Policy violation the browser reports, from the page itself and from the console. */
async function watchForViolations(page: Page): Promise<() => Promise<string[]>> {
  const consoleReports: string[] = [];
  page.on('console', (message) => {
    if (/content security policy/i.test(message.text())) {
      consoleReports.push(message.text());
    }
  });
  await page.addInitScript(() => {
    const seen: string[] = [];
    (window as unknown as { __csp: string[] }).__csp = seen;
    document.addEventListener('securitypolicyviolation', (event) => seen.push(`${event.violatedDirective}: ${event.blockedURI}`));
  });

  return async () => {
    const fromPage = await page.evaluate(() => (window as unknown as { __csp?: string[] }).__csp ?? []);
    return [...fromPage, ...consoleReports];
  };
}

async function settle(page: Page, testId: string) {
  await expect(page.getByTestId(testId).first()).toBeVisible();
}

test.describe('The strict Content-Security-Policy does not break the app', () => {
  test('the sign-in and status pages run without a violation', async ({ page }) => {
    const violations = await watchForViolations(page);

    await page.goto('/login');
    await expect(page.getByTestId('login-submit-btn')).toBeVisible();
    await page.goto('/status');
    await expect(page.getByTestId('status-title-text').or(page.locator('h1')).first()).toBeVisible();

    expect(await violations()).toEqual([]);
  });

  test('a Requester raises a VPN request, checks the reason and opens the request without a violation', async ({ page, request }) => {
    const violations = await watchForViolations(page);
    await signInAs(page, users.requester, '10.104.40.1');

    await page.goto('/my-requests');
    await settle(page, 'my-requests-title-text');
    await page.getByTestId('notifications-bell-btn').click();
    await expect(page.getByTestId('notifications-panel')).toBeVisible();
    await page.keyboard.press('Escape');

    await page.goto('/requests/new?mode=form');
    await page.getByTestId('new-request-subcategory-select').selectOption({ label: 'VPN Access' });
    await page.getByTestId('new-request-vpn-reason-input').fill('Client project that needs the internal systems.');
    await page.getByTestId('new-request-reason-check-btn').click();
    await page.waitForTimeout(1500);

    const headers = bearer(await loginAs(request, users.requester, '10.104.40.2'));
    const created = await request.post(`${apiUrl}/api/requests`, {
      headers,
      data: { title: `CSP tour ${Date.now()}`, description: 'Seen by the policy tour.', subCategoryId: SubCategory.Vpn, vpnStartDate: new Date(Date.now() + 7 * 86_400_000).toISOString().slice(0, 10), vpnDurationMonths: 3, vpnReason: 'Client project that needs the internal systems.' },
    });
    const { id } = (await created.json()) as { id: number };
    await page.goto(`/requests/${id}`);
    await settle(page, 'request-detail-title-text');

    expect(await violations()).toEqual([]);
  });

  test('the Admin opens every management screen and its dialogs without a violation', async ({ page }) => {
    const violations = await watchForViolations(page);
    await signInAs(page, users.admin, '10.104.41.1');

    await page.goto('/dashboard');
    await settle(page, 'dashboard-title-text');
    await page.goto('/dashboard/trends');
    await settle(page, 'dashboard-title-text');
    await expect(page.getByTestId('dashboard-trends')).toBeVisible();
    await page.goto('/admin/requests');
    await settle(page, 'all-requests-title-text');
    await page.goto('/admin/routing');
    await settle(page, 'routing-title-text');
    await page.getByTestId('routing-availability-btn').first().click();
    await expect(page.getByTestId('routing-availability-menu')).toBeVisible();
    await page.keyboard.press('Escape');
    await page.getByTestId('routing-edit-btn').first().click();
    await expect(page.getByRole('dialog').first()).toBeVisible();
    await page.keyboard.press('Escape');

    await page.goto('/admin/users');
    await settle(page, 'users-title-text');
    await page.getByTestId('users-create-btn').click();
    await expect(page.getByRole('dialog').first()).toBeVisible();
    await page.keyboard.press('Escape');

    await page.goto('/admin/audit');
    await settle(page, 'audit-title-text');
    await expect(page.getByTestId('audit-table')).toBeVisible();
    await page.waitForLoadState('networkidle');

    await page.goto('/admin/sign-ins');
    await settle(page, 'signins-title-text');
    await expect(page.getByTestId('signins-table')).toBeVisible();
    await page.waitForLoadState('networkidle');

    await page.goto('/admin/sub-categories');
    await settle(page, 'subcats-title-text');
    await page.getByTestId('subcats-create-btn').click();
    await expect(page.getByRole('dialog').first()).toBeVisible();
    await page.keyboard.press('Escape');

    expect(await violations()).toEqual([]);
  });

  test('the Assignee and the manager open their queues without a violation', async ({ page }) => {
    const violations = await watchForViolations(page);

    await signInAs(page, users.assignee, '10.104.42.1');
    await page.goto('/assigned');
    await page.waitForLoadState('networkidle');

    const managerPage = await page.context().newPage();
    const managerViolations = await watchForViolations(managerPage);
    await signInAs(managerPage, users.manager, '10.104.42.2');
    await managerPage.goto('/approvals');
    await managerPage.waitForLoadState('networkidle');

    expect(await violations()).toEqual([]);
    expect(await managerViolations()).toEqual([]);
  });

  test('the policy really is enforced: an injected inline script is blocked and reported', async ({ page }) => {
    const violations = await watchForViolations(page);
    await page.goto('/login');

    const ran = await page.evaluate(() => {
      const script = document.createElement('script');
      script.textContent = 'window.__injected = true';
      document.head.appendChild(script);
      return (window as unknown as { __injected?: boolean }).__injected === true;
    });

    expect(ran).toBe(false);
    expect((await violations()).some((entry) => entry.startsWith('script-src'))).toBe(true);
  });
});
