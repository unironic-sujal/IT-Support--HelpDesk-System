import { expect, test } from '@playwright/test';
import { apiUrl, assigneeCredentials, users } from '../support/env';
import { signInAs } from '../support/session';
import { getRequest, raiseAssigned } from '../support/workflow';

test('an Assignee works a request through the screens: start, hold for information, resume, resolve; the requester replies and reopens', async ({
  page,
  browser,
  request,
}) => {
  test.setTimeout(90_000);
  const s = await raiseAssigned(request, '10.90.1');
  const reference = (await getRequest(request, s.requester, s.id)).reference;

  // The Assignee finds the request in the queue and opens it.
  await signInAs(page, assigneeCredentials(s.assigneeName), '10.90.9.1');
  await page.goto('/assigned');
  await page.getByTestId('filter-search-input').fill(reference);
  await expect(page.getByTestId('assigned-requests-row')).toHaveCount(1);
  await expect(page.getByTestId('assigned-requests-row')).toContainText('On track');
  await page.getByTestId('assigned-requests-link').click();
  await expect(page.getByTestId('request-detail-reference-text')).toHaveText(reference);

  // Start work.
  await page.getByTestId('request-start-btn').click();
  await expect(page.getByTestId('request-status-badge').first()).toHaveText('In Progress');
  await expect(page.getByTestId('request-start-btn')).toHaveCount(0);

  // Hold for information: the message is required.
  await page.getByTestId('request-hold-btn').click();
  await page.getByTestId('workflow-confirm-btn').click();
  await expect(page.getByTestId('workflow-panel')).toContainText('is required');
  await page.getByTestId('workflow-message-input').fill('Which dock model is it?');
  await page.getByTestId('workflow-confirm-btn').click();
  await expect(page.getByTestId('request-status-badge').first()).toHaveText('Blocked · Information');
  await expect(page.getByTestId('request-detail-hold-notice')).toBeVisible();
  await expect(page.getByTestId('request-sla-badge-text')).toHaveText('Paused');
  await expect(page.getByTestId('comment-body-text').first()).toHaveText('Which dock model is it?');

  // An internal note is visible to the Assignee, not to the requester.
  await page.getByTestId('comment-internal-tab-btn').click();
  await page.getByTestId('comment-input').fill('Probably the firmware, check the vendor page.');
  await page.getByTestId('post-comment-btn').click();
  await expect(page.getByTestId('comment-internal-chip')).toHaveCount(1);

  // The requester sees the question but not the note, and replies.
  const requesterContext = await browser.newContext();
  const requesterPage = await requesterContext.newPage();
  await signInAs(requesterPage, users.requester, '10.90.9.2');
  await requesterPage.goto(`/requests/${s.id}`);
  await expect(requesterPage.getByTestId('comment-body-text')).toHaveCount(1);
  await expect(requesterPage.getByTestId('comment-internal-chip')).toHaveCount(0);
  await expect(requesterPage.getByTestId('comment-internal-tab-btn')).toHaveCount(0);
  await expect(requesterPage.getByTestId('request-detail-hold-notice')).toContainText('Reply on the request');
  await requesterPage.getByTestId('comment-input').fill('It is a Dell WD19.');
  await requesterPage.getByTestId('post-comment-btn').click();
  await expect(requesterPage.getByTestId('comment-body-text')).toHaveCount(2);
  await expect(requesterPage.getByTestId('request-detail-hold-notice')).toContainText('You have replied');

  // Resume, then resolve: the resolution comment is required.
  await page.getByTestId('request-resume-btn').click();
  await expect(page.getByTestId('request-status-badge').first()).toHaveText('In Progress');
  await page.getByTestId('request-resolve-btn').click();
  await page.getByTestId('workflow-confirm-btn').click();
  await expect(page.getByTestId('workflow-panel')).toContainText('is required');
  await page.getByTestId('workflow-message-input').fill('Updated the dock firmware.');
  await page.getByTestId('workflow-confirm-btn').click();
  await expect(page.getByTestId('request-status-badge').first()).toHaveText('Resolved');
  await expect(page.getByTestId('request-sla-badge-text')).toHaveText(/Met|Breached/);
  await expect(page.getByTestId('request-resolve-btn')).toHaveCount(0);

  // The requester reopens it.
  await requesterPage.reload();
  await expect(requesterPage.getByTestId('request-status-badge').first()).toHaveText('Resolved');
  await requesterPage.getByTestId('request-reopen-btn').click();
  await requesterPage.getByTestId('workflow-message-input').fill('The dock still drops the second monitor.');
  await requesterPage.getByTestId('workflow-confirm-btn').click();
  await expect(requesterPage.getByTestId('request-status-badge').first()).toHaveText('In Progress');
  await expect(requesterPage.getByTestId('request-history-item').first()).toContainText('reopened');

  await requesterContext.close();
});

test('an Assignee changes the priority within the allowed range and the SLA target follows', async ({ page, request }) => {
  const s = await raiseAssigned(request, '10.90.2', 'outage');
  expect((await getRequest(request, s.assignee, s.id)).priority).toBe('High');

  await signInAs(page, assigneeCredentials(s.assigneeName), '10.90.9.3');
  await page.goto(`/requests/${s.id}`);

  // The Outage minimum is High, so only Critical is offered.
  await expect(page.getByTestId('priority-select').locator('option')).toHaveText(['Critical (4h SLA)']);

  await page.getByTestId('priority-update-btn').click();
  await expect(page.getByTestId('priority-card')).toContainText('Reason is required');

  await page.getByTestId('priority-reason-input').fill('The whole floor is affected.');
  await page.getByTestId('priority-update-btn').click();
  await expect(page.getByTestId('request-detail-sla-target-text')).toHaveText('4h (Critical)');
  await expect(page.getByTestId('request-history-item').first()).toContainText('Priority raised to Critical');
});

test('a stale screen is refused with a clear message and reloads itself', async ({ page, request }) => {
  const s = await raiseAssigned(request, '10.90.3');

  await signInAs(page, assigneeCredentials(s.assigneeName), '10.90.9.4');
  await page.goto(`/requests/${s.id}`);
  await expect(page.getByTestId('request-start-btn')).toBeVisible();

  // Someone else (here: the API) starts the request while the screen still shows New.
  const started = await request.post(`${apiUrl}/api/requests/${s.id}/status`, { headers: s.assignee, data: { toStatus: 'InProgress' } });
  expect(started.status()).toBe(200);

  await page.getByTestId('request-start-btn').click();
  await expect(page.getByTestId('request-action-error-text')).toBeVisible();
  await expect(page.getByTestId('request-status-badge').first()).toHaveText('In Progress');
  await expect(page.getByTestId('request-start-btn')).toHaveCount(0);
});
