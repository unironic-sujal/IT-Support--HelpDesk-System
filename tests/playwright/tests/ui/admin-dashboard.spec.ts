import { expect, test, type Page } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, users } from '../support/env';
import { signInAs } from '../support/session';
import { changeStatus, raiseAssigned } from '../support/workflow';

/** Opens the list of open outages. The bar has the button from the second outage on. */
async function openOutageList(page: Page) {
  const toggle = page.getByTestId('dashboard-outage-toggle-btn');
  await expect(toggle).toBeVisible();
  if ((await toggle.getAttribute('aria-expanded')) === 'false') {
    await toggle.click();
  }
  await expect(toggle).toHaveAttribute('aria-expanded', 'true');
}

test.describe('Admin Operations Dashboard', () => {
  test('shows the queue, the open outage and the Assignee workload, and every card leads to its list', async ({ page, request }) => {
    const outage = await raiseAssigned(request, '10.101.20', 'outage');
    await raiseAssigned(request, '10.101.31', 'outage');
    await signInAs(page, users.admin, '10.101.21.1');

    await page.goto('/dashboard');
    await expect(page.getByTestId('dashboard-title-text')).toHaveText('Operations Dashboard');
    await expect(page.getByTestId('dashboard-open-card')).toBeVisible();

    // The numbers on the cards are the same numbers the lists show (US-8.3 AC2).
    const open = Number(await page.getByTestId('dashboard-open-value-text').innerText());
    expect(open).toBeGreaterThanOrEqual(1);

    // However many outages are open, they are one bar. Opening it lists each with its assignee and SLA.
    await expect(page.getByTestId('dashboard-outage-bar')).toHaveCount(1);
    await expect(page.getByTestId('dashboard-outage-count-text')).toContainText('open outages');
    await expect(page.getByTestId('dashboard-outage-lead-text')).toContainText('SLA');
    await openOutageList(page);
    const row = page.getByTestId('dashboard-outage-row').filter({ has: page.locator(`a[href="/requests/${outage.id}"]`) });
    await expect(row).toBeVisible();
    await expect(row.getByTestId('dashboard-outage-row-assignee-text')).toHaveText(`Assigned to ${outage.assigneeName}`);
    await expect(row.getByTestId('dashboard-outage-row-sla-text')).toContainText('SLA');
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

  test('the outage bar opens and closes, and lists the outages with the most urgent first', async ({ page, request }) => {
    await raiseAssigned(request, '10.101.32', 'outage');
    await raiseAssigned(request, '10.101.33', 'outage');
    await signInAs(page, users.admin, '10.101.34.1');
    await page.goto('/dashboard');

    await expect(page.getByTestId('dashboard-outage-bar')).toHaveCount(1);
    await expect(page.getByTestId('dashboard-outage-row')).toHaveCount(0);
    await expect(page.getByTestId('dashboard-outage-toggle-btn')).toHaveAttribute('aria-expanded', 'false');

    await openOutageList(page);
    const rows = page.getByTestId('dashboard-outage-row');
    expect(await rows.count()).toBeGreaterThanOrEqual(2);
    // The most urgent outage is both the lead of the bar and the first row of the list.
    const leadReference = (await page.getByTestId('dashboard-outage-lead-text').innerText()).match(/IT-\d+/)![0];
    await expect(rows.first().getByTestId('dashboard-outage-row-reference-text')).toHaveText(leadReference);

    await page.getByTestId('dashboard-outage-toggle-btn').click();
    await expect(page.getByTestId('dashboard-outage-row')).toHaveCount(0);
    await expect(page.getByTestId('dashboard-outage-toggle-btn')).toHaveAttribute('aria-expanded', 'false');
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

  test('Inspect outage opens the outage request, from the list and from the bar', async ({ page, request }) => {
    const outage = await raiseAssigned(request, '10.101.22', 'outage');
    await raiseAssigned(request, '10.101.41', 'outage');
    await signInAs(page, users.admin, '10.101.23.1');

    await page.goto('/dashboard');
    await openOutageList(page);
    await page.locator(`[data-testid="dashboard-outage-row-inspect-link"][href="/requests/${outage.id}"]`).click();
    await expect(page).toHaveURL(new RegExp(`/requests/${outage.id}$`));

    await page.goto('/dashboard');
    await page.getByTestId('dashboard-outage-lead-link').click();
    await expect(page).toHaveURL(/\/requests\/\d+$/);
  });

  test('the status rows, priority rows and health links open the matching filtered list', async ({ page }) => {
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

  test('the SLA health accounts for every open request exactly once', async ({ page, request }) => {
    await raiseAssigned(request, '10.101.35');
    await signInAs(page, users.admin, '10.101.36.1');
    await page.goto('/dashboard');

    const number = async (id: string) => Number(await page.getByTestId(id).innerText());
    await expect(page.getByTestId('dashboard-sla-summary-text')).toHaveText(/^\d+% of the \d+ open requests? are on track\.$/);
    const open = await number('dashboard-open-value-text');
    const parts =
      (await number('dashboard-on-track-value-text')) +
      (await number('dashboard-at-risk-value-text')) +
      (await number('dashboard-sla-overdue-value-text')) +
      (await number('dashboard-on-hold-value-text'));
    expect(parts).toBe(open);
    await expect(page.locator('[data-testid="dashboard-sla-card"] [role="img"]').first()).toHaveAttribute(
      'aria-label',
      /^On track \d+, At risk \d+, Overdue \d+, On hold \d+$/,
    );
  });

  test('the trends follow the range and the grouping, and say so when a range is empty', async ({ page, request }) => {
    await raiseAssigned(request, '10.101.25');
    await signInAs(page, users.admin, '10.101.26.1');
    await page.goto('/dashboard/trends');

    await expect(page.getByTestId('dashboard-trend-chart')).toBeVisible();
    await expect(page.getByTestId('dashboard-trend-point')).toHaveCount(30);
    await expect(page.getByTestId('dashboard-subcategory-row').filter({ hasText: 'Hardware' })).toBeVisible();
    await expect(page.getByTestId('dashboard-range-30-btn')).toHaveAttribute('aria-pressed', 'true');

    await page.getByTestId('dashboard-range-7-btn').click();
    await expect(page.getByTestId('dashboard-trend-point')).toHaveCount(7);
    await expect(page.getByTestId('dashboard-range-7-btn')).toHaveAttribute('aria-pressed', 'true');

    await page.getByTestId('dashboard-range-90-btn').click();
    await expect(page.getByTestId('dashboard-trend-point')).toHaveCount(90);

    await page.getByTestId('dashboard-range-7-btn').click();
    await expect(page.getByTestId('dashboard-trend-point')).toHaveCount(7);
    await page.getByTestId('dashboard-group-week-btn').click();
    await expect(page.getByTestId('dashboard-group-week-btn')).toHaveAttribute('aria-pressed', 'true');
    // The grouping changes after the new numbers arrive, so wait for the points to settle instead of counting once.
    await expect.poll(() => page.getByTestId('dashboard-trend-point').count()).toBeLessThanOrEqual(2);

    // A range in the past has no requests: an empty state, not an empty chart.
    await page.getByTestId('dashboard-range-custom-btn').click();
    await page.getByTestId('dashboard-range-from-input').fill('2020-01-01');
    await page.getByTestId('dashboard-range-to-input').fill('2020-01-31');
    await expect(page.getByTestId('dashboard-trend-empty')).toBeVisible();
    await expect(page.getByTestId('dashboard-trend-chart')).toHaveCount(0);

    // An end before the start is refused on the screen.
    await page.getByTestId('dashboard-range-from-input').fill('2020-03-01');
    await expect(page.getByTestId('dashboard-range-error-text')).toBeVisible();
  });

  test('each headline figure of the range is set beside the stretch before it', async ({ page, request }) => {
    await raiseAssigned(request, '10.101.37');
    await signInAs(page, users.admin, '10.101.38.1');
    await page.goto('/dashboard/trends');

    await expect(page.getByTestId('dashboard-range-text')).toContainText('compared with');
    expect(Number(await page.getByTestId('dashboard-trend-created-value-text').innerText())).toBeGreaterThanOrEqual(1);
    await expect(page.getByTestId('dashboard-trend-created-delta-text')).toContainText(
      /vs the previous 30 days|Nothing to compare with yet/,
    );
    await expect(page.getByTestId('dashboard-trend-resolved-value-text')).toHaveText(/^\d+$/);
    await expect(page.getByTestId('dashboard-trend-sla-value-text')).toHaveText(/^(\d+%|—)$/);
    await expect(page.getByTestId('dashboard-trend-resolve-time-value-text')).toHaveText(/^(n\/a|\d+[dhm].*)$/);
    await expect(page.getByTestId('dashboard-trend-satisfaction-value-text')).toHaveText(/^([1-5]\.\d \/ 5|—)$/);

    // Changing the range changes the comparison.
    await page.getByTestId('dashboard-range-7-btn').click();
    await expect(page.getByTestId('dashboard-trend-created-delta-text')).toContainText(
      /vs the previous 7 days|Nothing to compare with yet/,
    );
  });

  test('the chart shows both figures of a day under the pointer, and every figure is in the table view', async ({ page, request }) => {
    await raiseAssigned(request, '10.101.42');
    await signInAs(page, users.admin, '10.101.43.1');
    await page.goto('/dashboard/trends');

    const chart = page.getByTestId('dashboard-trend-chart');
    await expect(chart).toBeVisible();
    await chart.hover({ position: { x: 300, y: 120 } });
    await expect(page.getByTestId('dashboard-trend-tooltip')).toBeVisible();
    await expect(page.getByTestId('dashboard-trend-tooltip-title-text')).toHaveText(/^\s*\d{1,2} \w{3} \d{4}\s*$/);
    await expect(page.getByTestId('dashboard-trend-tooltip-created-text')).toHaveText(/^\s*\d+\s*$/);
    await page.mouse.move(0, 0);
    await expect(page.getByTestId('dashboard-trend-tooltip')).toHaveCount(0);

    // The same reading from the keyboard.
    await chart.focus();
    await page.keyboard.press('End');
    await expect(page.getByTestId('dashboard-trend-tooltip')).toBeVisible();

    await page.getByTestId('dashboard-trend-table-btn').click();
    await expect(page.getByTestId('dashboard-trend-table-row')).toHaveCount(30);
    await expect(page.getByTestId('dashboard-trend-chart')).toHaveCount(0);
    await page.getByTestId('dashboard-trend-chart-btn').click();
    await expect(page.getByTestId('dashboard-trend-chart')).toBeVisible();
  });

  test('a resolved outage leaves the outage list after Refresh', async ({ page, request }) => {
    const outage = await raiseAssigned(request, '10.101.27', 'outage');
    await raiseAssigned(request, '10.101.28', 'outage');
    await signInAs(page, users.admin, '10.101.29.1');
    await page.goto('/dashboard');

    await openOutageList(page);
    const link = page.locator(`[data-testid="dashboard-outage-row-inspect-link"][href="/requests/${outage.id}"]`);
    await expect(link).toHaveCount(1);
    const before = await page.getByTestId('dashboard-outage-row').count();

    await changeStatus(request, outage.assignee, outage.id, { toStatus: 'InProgress' });
    await changeStatus(request, outage.assignee, outage.id, { toStatus: 'Resolved', comment: 'Restarted the mail relay.' });
    await page.getByTestId('dashboard-refresh-btn').click();

    await expect(link).toHaveCount(0);
    await expect(page.getByTestId('dashboard-outage-row')).toHaveCount(before - 1);
  });

  test('shows an error with a retry when the dashboard cannot be loaded, and the trends page does not depend on it', async ({ page }) => {
    await signInAs(page, users.admin, '10.101.30.3');
    await page.route('**/api/admin/reports/dashboard', (route) =>
      route.fulfill({ status: 500, contentType: 'application/problem+json', body: JSON.stringify({ title: 'Server error', status: 500 }) }),
    );

    await page.goto('/dashboard');
    await expect(page.getByTestId('dashboard-error')).toBeVisible();

    // The Trends tab has its own figures: they show, and the AI help is left out because its figures come with the dashboard's.
    await page.getByTestId('dashboard-tab-trends-link').click();
    await expect(page.getByTestId('dashboard-trend-tiles')).toBeVisible();
    await expect(page.getByTestId('dashboard-ai-usage-text')).toHaveCount(0);

    await page.getByTestId('dashboard-tab-live-link').click();
    await expect(page.getByTestId('dashboard-error')).toBeVisible();
    await page.unroute('**/api/admin/reports/dashboard');
    await page.getByTestId('dashboard-error').getByRole('button').click();
    await expect(page.getByTestId('dashboard-open-card')).toBeVisible();
  });

  test('shows an error with a retry when only the trends cannot be loaded, and the AI help is still there', async ({ page }) => {
    await signInAs(page, users.admin, '10.101.30.4');
    await page.route('**/api/admin/reports/volumes**', (route) =>
      route.fulfill({ status: 500, contentType: 'application/problem+json', body: JSON.stringify({ title: 'Server error', status: 500 }) }),
    );

    await page.goto('/dashboard/trends');
    await expect(page.getByTestId('dashboard-trend-error')).toBeVisible();
    await expect(page.getByTestId('digest-card')).toBeVisible();

    await page.unroute('**/api/admin/reports/volumes**');
    await page.getByTestId('dashboard-trend-error').getByRole('button').click();
    await expect(page.getByTestId('dashboard-trend-chart')).toBeVisible();
  });

  test('Right now and Trends are tabs with their own addresses, and the Dashboard link in the menu stays lit on both', async ({ page }) => {
    await signInAs(page, users.admin, '10.101.30.5');
    await page.goto('/dashboard');

    await expect(page.getByTestId('dashboard-tab-live-link')).toHaveAttribute('aria-current', 'page');
    await expect(page.getByTestId('nav-dashboard-link')).toHaveAttribute('aria-current', 'page');
    await expect(page.getByTestId('dashboard-open-card')).toBeVisible();
    // The trends, the digest and the AI usage are not on this tab.
    await expect(page.getByTestId('dashboard-trends')).toHaveCount(0);
    await expect(page.getByTestId('digest-card')).toHaveCount(0);
    await expect(page.getByTestId('dashboard-ai-usage-text')).toHaveCount(0);

    await page.getByTestId('dashboard-tab-trends-link').click();
    await expect(page).toHaveURL(/\/dashboard\/trends$/);
    await expect(page).toHaveTitle(/Trends/);
    await expect(page.getByTestId('dashboard-tab-trends-link')).toHaveAttribute('aria-current', 'page');
    await expect(page.getByTestId('dashboard-tab-live-link')).not.toHaveAttribute('aria-current', 'page');
    await expect(page.getByTestId('nav-dashboard-link')).toHaveAttribute('aria-current', 'page');
    await expect(page.getByTestId('dashboard-trends')).toBeVisible();
    await expect(page.getByTestId('digest-card')).toBeVisible();
    await expect(page.getByTestId('dashboard-ai-usage-text')).toBeVisible();
    await expect(page.getByTestId('dashboard-open-card')).toHaveCount(0);

    // A refresh lands on the same tab, and the first tab leads back.
    await page.reload();
    await expect(page.getByTestId('dashboard-trends')).toBeVisible();
    await page.getByTestId('dashboard-tab-live-link').click();
    await expect(page).toHaveURL(/\/dashboard$/);
    await expect(page.getByTestId('dashboard-open-card')).toBeVisible();
  });

  test('a Requester and an Assignee cannot open the Dashboard or its Trends', async ({ page, request }) => {
    const requesterToken = await loginAs(request, users.requester, '10.101.30.1');
    expect((await request.get(`${apiUrl}/api/admin/reports/dashboard`, { headers: bearer(requesterToken) })).status()).toBe(403);

    await signInAs(page, users.assignee, '10.101.30.2');
    for (const path of ['/dashboard', '/dashboard/trends']) {
      await page.goto(path);
      await expect(page.getByTestId('dashboard-title-text')).toHaveCount(0);
      await expect(page.getByTestId('assigned-requests-title-text')).toBeVisible();
    }
  });
});
