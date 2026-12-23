import { expect, test } from '@playwright/test';
import { assigneeCredentials, users } from '../support/env';
import { signInAs } from '../support/session';
import { raiseAssigned } from '../support/workflow';

test.describe('Assignee suggestion on the request page', () => {
  test('the Admin asks for a suggestion, sees the numbers, chooses the pick, and reassigns', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.106.52');
    await signInAs(page, users.admin, '10.106.52.9');
    await page.goto(`/requests/${scenario.id}`);

    await expect(page.getByTestId('assign-card')).toBeVisible();
    await expect(page.getByTestId('assign-suggestion')).toHaveCount(0);
    await page.getByTestId('assign-suggest-btn').click();
    await expect(page.getByTestId('assign-suggestion')).toBeVisible();
    await expect(page.getByTestId('assign-suggestion-label-text').or(page.getByTestId('assign-suggestion-none-text'))).toBeVisible();

    await page.getByTestId('assign-suggestion-why-btn').click();
    const rows = page.getByTestId('assign-suggestion-row');
    await expect(rows.first()).toBeVisible();
    expect(await rows.count()).toBeGreaterThanOrEqual(2);
    await expect(page.getByTestId('assign-suggestion-numbers').getByText('Current')).toBeVisible();

    const none = await page.getByTestId('assign-suggestion-none-text').count();
    test.skip(none > 0, 'Nobody else can take this request right now.');

    const pickName = (await page.getByTestId('assign-suggestion-name-text').textContent())!.trim();
    expect(pickName).not.toBe(scenario.assigneeName);
    await expect(page.getByTestId('assign-suggestion-reason-text')).not.toBeEmpty();

    await page.getByTestId('assign-suggestion-choose-btn').click();
    await expect(page.getByTestId('assign-select').locator('option:checked')).toContainText(pickName);
    await expect(page.getByTestId('request-detail-assignee-text')).toContainText(scenario.assigneeName);

    await page.getByTestId('assign-btn').click();
    await expect(page.getByTestId('request-detail-assignee-text')).toContainText(pickName);
    await expect(page.getByTestId('assign-suggestion')).toHaveCount(0);
  });

  test('a suggestion that fails leaves the list to choose from', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.106.59');
    await signInAs(page, users.admin, '10.106.59.9');
    await page.route('**/assignee-suggestions', (route) =>
      route.fulfill({ status: 500, contentType: 'application/json', body: JSON.stringify({ status: 500, title: 'Error', traceId: 't' }) }),
    );
    await page.goto(`/requests/${scenario.id}`);

    await page.getByTestId('assign-suggest-btn').click();

    await expect(page.getByTestId('assign-suggestion-note-text')).toContainText('could not be made');
    await expect(page.getByTestId('assign-select')).toBeVisible();
  });

  test('an Assignee never sees the suggestion button', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.106.60');
    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.106.60.9');

    await page.goto(`/requests/${scenario.id}`);

    await expect(page.getByTestId('request-detail-reference-text')).toBeVisible();
    await expect(page.getByTestId('assign-card')).toHaveCount(0);
    await expect(page.getByTestId('assign-suggest-btn')).toHaveCount(0);
  });

  test('the Trends page says how much the AI help was used', async ({ page }) => {
    await signInAs(page, users.admin, '10.106.52.59');
    await page.goto('/dashboard/trends');

    await expect(page.getByTestId('dashboard-ai-usage-text')).toContainText('AI help (30d)');
    await expect(page.getByTestId('dashboard-ai-usage-text')).toContainText('chat draft');
    await expect(page.getByTestId('dashboard-ai-usage-text')).toContainText('suggestion');
    await expect(page.getByTestId('dashboard-ai-usage-text')).toContainText('priority suggestion');
  });
});
