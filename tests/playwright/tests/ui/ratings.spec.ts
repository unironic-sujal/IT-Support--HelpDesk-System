import { expect, test } from '@playwright/test';
import { apiUrl, assigneeCredentials, users } from '../support/env';
import { signInAs } from '../support/session';
import { raiseAssigned, resolveAsAssignee } from '../support/workflow';

test.describe('Rating the resolution', () => {
  test('the Requester rates a resolved request, changes the rating, and support sees it', async ({ page, request }) => {
    const policyReports: string[] = [];
    page.on('console', (message) => {
      if (/content security policy/i.test(message.text())) {
        policyReports.push(message.text());
      }
    });
    const scenario = await raiseAssigned(request, '10.106.20');
    await signInAs(page, users.requester, '10.106.20.9');
    await page.goto(`/requests/${scenario.id}`);
    await expect(page.getByTestId('request-detail-reference-text')).toBeVisible();
    await expect(page.getByTestId('rating-card'), 'nothing to rate while it is open').toHaveCount(0);

    await resolveAsAssignee(request, scenario);
    await page.reload();
    const card = page.getByTestId('rating-card');
    await expect(card).toContainText('How did we do?');

    // A star is needed first.
    await page.getByTestId('rating-submit-btn').click();
    await expect(page.getByTestId('rating-score-error-text')).toContainText('Choose a rating from 1 to 5 stars.');

    // The stars work from the keyboard, like any radio group.
    await page.getByRole('radio', { name: '3 stars' }).check({ force: true });
    await page.getByRole('radio', { name: '3 stars' }).focus();
    await page.keyboard.press('ArrowRight');
    await expect(page.getByRole('radio', { name: '4 stars' })).toBeChecked();
    await expect(page.getByTestId('rating-word-text')).toHaveText('Happy');

    await page.getByTestId('rating-comment-input').fill('Quick and polite.');
    await page.getByTestId('rating-submit-btn').click();

    await expect(page.getByTestId('rating-summary-text')).toContainText('4 of 5 · Happy');
    await expect(page.getByTestId('rating-comment-text')).toHaveText('Quick and polite.');
    await expect(card).toContainText('Your rating');
    await expect(page.getByTestId('request-history-card')).toContainText('Rated 4 of 5');

    await page.getByTestId('rating-change-btn').click();
    await page.getByRole('radio', { name: '5 stars' }).check({ force: true });
    await page.getByTestId('rating-submit-btn').click();
    await expect(page.getByTestId('rating-summary-text')).toContainText('5 of 5 · Very happy');
    await expect(page.getByTestId('request-history-card')).toContainText('Rating changed: 4 to 5 of 5');

    // The Assignee sees the answer, but cannot change it, and the bell tells them.
    await page.getByTestId('app-logout-btn').click();
    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.106.20.10');
    await page.goto(`/requests/${scenario.id}`);
    await expect(page.getByTestId('rating-card')).toContainText('Requester rating');
    await expect(page.getByTestId('rating-summary-text')).toContainText('5 of 5');
    await expect(page.getByTestId('rating-change-btn')).toHaveCount(0);
    await expect(page.getByTestId('rating-star-radio')).toHaveCount(0);

    await page.getByTestId('notifications-bell-btn').click();
    await expect(page.getByTestId('notifications-item').filter({ hasText: 'rated the resolution 5 of 5' }).first()).toBeVisible();
    expect(policyReports, 'the stars are drawn without inline styles or scripts').toEqual([]);
  });

  test('reopening the request takes the rating away, and a new resolution asks again', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.106.21');
    await resolveAsAssignee(request, scenario);
    await request.put(`${apiUrl}/api/requests/${scenario.id}/rating`, { headers: scenario.requester, data: { score: 2, comment: 'Not fixed.' } });

    await signInAs(page, users.requester, '10.106.21.9');
    await page.goto(`/requests/${scenario.id}`);
    await expect(page.getByTestId('rating-summary-text')).toContainText('2 of 5');

    await page.getByTestId('request-reopen-btn').click();
    await page.getByTestId('workflow-message-input').fill('Still broken.');
    await page.getByTestId('workflow-confirm-btn').click();
    await expect(page.getByTestId('rating-card')).toHaveCount(0);

    await resolveAsAssignee(request, scenario);
    await page.reload();
    await expect(page.getByTestId('rating-card')).toContainText('How did we do?');
    await expect(page.getByTestId('rating-summary-text')).toHaveCount(0);
    await expect(page.getByTestId('request-history-card')).toContainText('Rated 2 of 5');
  });

  test('the Trends tab shows the satisfaction of the last thirty days, its default range', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.106.22');
    await resolveAsAssignee(request, scenario);
    await request.put(`${apiUrl}/api/requests/${scenario.id}/rating`, { headers: scenario.requester, data: { score: 5, comment: null } });

    await signInAs(page, users.admin, '10.106.22.9');
    await page.goto('/dashboard/trends');

    await expect(page.getByTestId('dashboard-trend-satisfaction-value-text')).toHaveText(/^[1-5]\.\d \/ 5$/);
    await expect(page.getByTestId('dashboard-trend-satisfaction-caption-text')).toHaveText(/^\s*\d+ ratings? from Requesters\s*$/);
  });
});
