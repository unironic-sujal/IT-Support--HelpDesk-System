import { expect, test } from '@playwright/test';
import { assigneeCredentials, users } from '../support/env';
import { signInAs } from '../support/session';
import { raiseAssigned } from '../support/workflow';

const BLOCKED_AND_MANY = 'I cannot work at all and my whole team is stuck behind the same fault.';

test.describe('Priority suggestion on the request page', () => {
  test('the Assignee asks for a suggestion, uses it, and updates the priority', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.106.81', 'hardware', BLOCKED_AND_MANY);
    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.106.81.9');
    await page.goto(`/requests/${scenario.id}`);

    await expect(page.getByTestId('priority-card')).toBeVisible();
    await expect(page.getByTestId('priority-suggestion')).toHaveCount(0);
    await page.getByTestId('priority-suggest-btn').click();
    await expect(page.getByTestId('priority-suggestion-priority-text').or(page.getByTestId('priority-suggestion-note-text'))).toBeVisible();

    const none = await page.getByTestId('priority-suggestion-note-text').count();
    test.skip(none > 0, 'The provider did not read this request as urgent.');

    await expect(page.getByTestId('priority-suggestion-priority-text')).toHaveText('Critical');
    await expect(page.getByTestId('priority-suggestion-label-text')).toContainText('suggestion');
    await expect(page.getByTestId('priority-suggestion-reason-text').first()).toContainText('start at Medium priority');

    // Asking changes nothing: the choice and the reason are only filled in when the person says so.
    await expect(page.getByTestId('priority-reason-input')).toHaveValue('');
    await page.getByTestId('priority-suggestion-use-btn').click();
    await expect(page.getByTestId('priority-select').locator('option:checked')).toContainText('Critical');
    await expect(page.getByTestId('priority-reason-input')).not.toHaveValue('');
    await expect(page.getByTestId('request-detail-sla-target-text')).not.toHaveText('4h (Critical)');

    await page.getByTestId('priority-update-btn').click();
    await expect(page.getByTestId('request-detail-sla-target-text')).toHaveText('4h (Critical)');
    await expect(page.getByTestId('request-history-item').first()).toContainText('Priority raised to Critical');
    await expect(page.getByTestId('priority-suggestion')).toHaveCount(0);
  });

  test('the Admin gets the suggestion too', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.106.82', 'hardware', BLOCKED_AND_MANY);
    await signInAs(page, users.admin, '10.106.82.9');
    await page.goto(`/requests/${scenario.id}`);

    await page.getByTestId('priority-suggest-btn').click();

    await expect(page.getByTestId('priority-suggestion-priority-text').or(page.getByTestId('priority-suggestion-note-text'))).toBeVisible();
  });

  test('a suggestion that fails leaves the form to fill in', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.106.83');
    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.106.83.9');
    await page.route('**/priority-suggestion', (route) =>
      route.fulfill({ status: 500, contentType: 'application/json', body: JSON.stringify({ status: 500, title: 'Error', traceId: 't' }) }),
    );
    await page.goto(`/requests/${scenario.id}`);

    await page.getByTestId('priority-suggest-btn').click();

    await expect(page.getByTestId('priority-suggestion-note-text')).toContainText('could not be made');
    await expect(page.getByTestId('priority-select')).toBeVisible();
    await expect(page.getByTestId('priority-select')).toBeEnabled();
  });

  test('a Requester never sees the priority card or the suggestion', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.106.84');
    await signInAs(page, users.requester, '10.106.84.9');

    await page.goto(`/requests/${scenario.id}`);

    await expect(page.getByTestId('request-detail-reference-text')).toBeVisible();
    await expect(page.getByTestId('priority-card')).toHaveCount(0);
    await expect(page.getByTestId('priority-suggest-btn')).toHaveCount(0);
  });
});
