import { expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, users } from '../support/env';
import { signInAs } from '../support/session';
import { changeStatus, raiseAssigned } from '../support/workflow';

test.describe('Admin Operations Dashboard', () => {
  test('shows the queue, the open outage and the Assignee workload, and every card leads to its list', async ({ page, request }) => {
    const outage = await raiseAssigned(request, '10.101.20', 'outage');
    await signInAs(page, users.admin, '10.101.21.1');

    await page.goto('/dashboard');
    await expect(page.getByTestId('dashboard-title-text')).toHaveText('Operations Dashboard');
    await expect(page.getByTestId('dashboard-open-card')).toBeVisible();

    // The numbers on the cards are the same numbers the lists show (US-8.3 AC2).
    const open = Number(await page.getByTestId('dashboard-open-value-text').innerText());
    expect(open).toBeGreaterThanOrEqual(1);

    // The open outage is in the red strip with its assignee and a way to inspect it.
    const strip = page.getByTestId('dashboard-outage-strip').filter({ hasText: `Assigned to ${outage.assigneeName}` }).first();
    await expect(strip).toBeVisible();
    await expect(strip.getByTestId('dashboard-outage-summary-text')).toContainText('SLA:');
    await expect(page.getByTestId('dashboard-outages-value-text')).not.toHaveText('0');

    // Each Assignee has a workload row.
    await expect(page.getByTestId('dashboard-workload-row').filter({ hasText: 'Sam Assignee' })).toBeVisible();
    await expect(page.getByTestId('dashboard-workload-row').filter({ hasText: 'Neha Assignee' })).toBeVisible();

    // The Open card opens All Requests on the Open view, with the same count in its tab.
    await page.getByTestId('dashboard-open-card').click();
    await expect(page).toHaveURL(/\/admin\/requests\?view=Open/);
    await expect(page.getByTestId('all-requests-tab-open-btn')).toHaveAttribute('aria-selected', 'true');
    await expect(page.getByTestId('all-requests-tab-open-btn')).toContainText(`(${open})`);
  });

  test('the Open Outages card opens the Open view with the outage sub-category chosen in the filter', async ({ page, request }) => {
    await raiseAssigned(request, '10.105.40', 'outage');
    await signInAs(page, users.admin, '10.105.41.1');

    await page.goto('/dashboard');
    await page.getByTestId('dashboard-outages-card').click();

    await expect(page).toHaveURL(/\/admin\/requests\?view=Open&subCategoryId=4/);
    await expect(page.getByTestId('all-requests-tab-open-btn')).toHaveAttribute('aria-selected', 'true');
    await expect(page.getByTestId('filter-subcategory-select').locator('option:checked')).toHaveText('Server / Network Outage');
    await expect(page.getByTestId('all-requests-row').first()).toBeVisible();
  });

  test('Inspect outage opens the outage request', async ({ page, request }) => {
    const outage = await raiseAssigned(request, '10.101.22', 'outage');
    await signInAs(page, users.admin, '10.101.23.1');

    await page.goto('/dashboard');
    await page
      .getByTestId('dashboard-outage-strip')
      .filter({ has: page.getByText(`Assigned to ${outage.assigneeName}`) })
      .first()
      .getByTestId('dashboard-outage-inspect-link')
      .click();

    await expect(page).toHaveURL(/\/requests\/\d+$/);
  });

  test('the status rows, priority rows and health chips open the matching filtered list', async ({ page }) => {
    await signInAs(page, users.admin, '10.101.24.1');
    await page.goto('/dashboard');

    await page.getByTestId('dashboard-status-row').filter({ hasText: 'In Progress' }).click();
    await expect(page).toHaveURL(/status=InProgress/);
    await expect(page.getByTestId('all-requests-title-text')).toBeVisible();

    await page.goto('/dashboard');
    await page.getByTestId('dashboard-at-risk-link').click();
    await expect(page).toHaveURL(/view=AtRisk/);
    await expect(page.getByTestId('all-requests-tab-at-risk-btn')).toHaveAttribute('aria-selected', 'true');

    await page.goto('/dashboard');
    await page.getByTestId('dashboard-approval-late-link').click();
    await expect(page).toHaveURL(/view=ApprovalWaitingTooLong/);
    await expect(page.getByTestId('all-requests-tab-approval-late-btn')).toHaveAttribute('aria-selected', 'true');
  });

  test('the volume report changes with the range and the day or week grouping, and says so when empty', async ({ page, request }) => {
    await raiseAssigned(request, '10.101.25');
    await signInAs(page, users.admin, '10.101.26.1');
    await page.goto('/dashboard');

    await expect(page.getByTestId('dashboard-volume-chart')).toBeVisible();
    await expect(page.getByTestId('dashboard-volume-bar')).toHaveCount(30);
    await expect(page.getByTestId('dashboard-subcategory-row').filter({ hasText: 'Hardware' })).toBeVisible();

    await page.getByTestId('dashboard-volume-preset-7-btn').click();
    await expect(page.getByTestId('dashboard-volume-bar')).toHaveCount(7);

    await page.getByTestId('dashboard-volume-week-btn').click();
    await expect(page.getByTestId('dashboard-volume-week-btn')).toHaveAttribute('aria-pressed', 'true');
    // The grouping changes after the new numbers arrive, so wait for the bars to settle instead of counting once.
    await expect.poll(() => page.getByTestId('dashboard-volume-bar').count()).toBeLessThanOrEqual(2);

    // A range in the past has no requests: an empty state, not an empty chart.
    await page.getByTestId('dashboard-volume-from-input').fill('2020-01-01');
    await page.getByTestId('dashboard-volume-to-input').fill('2020-01-31');
    await expect(page.getByTestId('dashboard-volume-empty')).toBeVisible();
    await expect(page.getByTestId('dashboard-volume-chart')).toHaveCount(0);

    // An end before the start is refused on the screen.
    await page.getByTestId('dashboard-volume-from-input').fill('2020-03-01');
    await expect(page.getByTestId('dashboard-volume-range-error-text')).toBeVisible();
  });

  test('a resolved outage leaves the strip after Refresh', async ({ page, request }) => {
    const outage = await raiseAssigned(request, '10.101.27', 'outage');
    await signInAs(page, users.admin, '10.101.28.1');
    await page.goto('/dashboard');

    const strip = page.getByTestId('dashboard-outage-strip').filter({ has: page.getByText(outage.assigneeName) });
    await expect(strip.first()).toBeVisible();
    const before = await strip.count();

    await changeStatus(request, outage.assignee, outage.id, { toStatus: 'InProgress' });
    await changeStatus(request, outage.assignee, outage.id, { toStatus: 'Resolved', comment: 'Restarted the mail relay.' });
    await page.getByTestId('dashboard-refresh-btn').click();

    await expect(strip).toHaveCount(before - 1);
  });

  test('shows an error with a retry when the dashboard cannot be loaded', async ({ page }) => {
    await signInAs(page, users.admin, '10.101.29.1');
    await page.route('**/api/admin/reports/dashboard', (route) => route.fulfill({ status: 500, contentType: 'application/problem+json', body: JSON.stringify({ title: 'Server error', status: 500 }) }));

    await page.goto('/dashboard');
    await expect(page.getByTestId('dashboard-error')).toBeVisible();

    await page.unroute('**/api/admin/reports/dashboard');
    await page.getByTestId('dashboard-error').getByRole('button').click();
    await expect(page.getByTestId('dashboard-open-card')).toBeVisible();
  });

  test('a Requester and an Assignee cannot open the Dashboard', async ({ page, request }) => {
    const requesterToken = await loginAs(request, users.requester, '10.101.30.1');
    expect((await request.get(`${apiUrl}/api/admin/reports/dashboard`, { headers: bearer(requesterToken) })).status()).toBe(403);

    await signInAs(page, users.assignee, '10.101.30.2');
    await page.goto('/dashboard');
    await expect(page.getByTestId('dashboard-title-text')).toHaveCount(0);
    await expect(page.getByTestId('assigned-requests-title-text')).toBeVisible();
  });
});
