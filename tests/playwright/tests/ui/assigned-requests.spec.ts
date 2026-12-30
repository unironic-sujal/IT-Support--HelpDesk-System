import { expect, test } from '@playwright/test';
import { apiUrl, assigneeCredentials, users } from '../support/env';
import { signInAs } from '../support/session';
import { changeStatus, getRequest, raiseAssigned } from '../support/workflow';

test('the queue tells the Assignee that a requester answered, and lists just those requests', async ({ page, request }) => {
  const s = await raiseAssigned(request, '10.90.4');
  const reference = (await getRequest(request, s.assignee, s.id)).reference;
  expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' })).status()).toBe(200);
  expect(
    (await changeStatus(request, s.assignee, s.id, { toStatus: 'BlockedWaitingForApproval', holdReason: 'Information', comment: 'Which dock?' })).status(),
  ).toBe(200);
  const reply = await request.post(`${apiUrl}/api/requests/${s.id}/comments`, {
    headers: s.requester,
    data: { body: 'It is a Dell WD19.', isInternal: false },
  });
  expect(reply.status()).toBe(201);

  await signInAs(page, assigneeCredentials(s.assigneeName), '10.90.4.9');
  await page.goto('/assigned');
  await expect(page.getByTestId('assigned-requests-replied-text')).toContainText('still on hold');
  await page.getByTestId('assigned-requests-replied-btn').click();
  await expect(page).toHaveURL(/view=RequesterReplied/);

  await page.getByTestId('filter-search-input').fill(reference);
  await expect(page.getByTestId('assigned-requests-row')).toHaveCount(1);
  await expect(page.getByTestId('assigned-requests-replied-row-text')).toHaveText(/Requester replied/);

  // Resuming the work takes it off the list. The status changes only because the Assignee did it.
  await page.getByTestId('assigned-requests-link').click();
  await page.getByTestId('request-resume-btn').click();
  await expect(page.getByTestId('request-status-badge').first()).toHaveText('In Progress');
  await page.goto(`/assigned?view=RequesterReplied&search=${reference}`);
  await expect(page.getByTestId('assigned-requests-no-match-card')).toBeVisible();
});

test('the queue names the sub-categories an available Assignee gets new requests from', async ({ page, request }) => {
  const s = await raiseAssigned(request, '10.90.10');

  await signInAs(page, assigneeCredentials(s.assigneeName), '10.90.10.8');
  await page.goto('/assigned');
  await expect(page.getByTestId('availability-status-text')).toContainText('Available');
  await expect(page.getByTestId('availability-detail-text')).toContainText('Hardware');
});

test('the queue tells an unavailable Assignee that nothing new comes', async ({ page }) => {
  await signInAs(page, users.unavailableAssignee, '10.90.10.9');
  await page.goto('/assigned');
  await expect(page.getByTestId('availability-status-text')).toContainText('Unavailable');
  await expect(page.getByTestId('availability-detail-text')).toContainText('New requests are not assigned to you automatically');
});

test('the tabs change what the queue lists and keep the search', async ({ page, request }) => {
  const s = await raiseAssigned(request, '10.90.5');
  const reference = (await getRequest(request, s.assignee, s.id)).reference;

  await signInAs(page, assigneeCredentials(s.assigneeName), '10.90.5.9');
  await page.goto('/assigned');
  await expect(page.getByTestId('assigned-requests-view-open-btn')).toHaveAttribute('aria-selected', 'true');
  await expect(page.getByTestId('assigned-requests-view-open-btn')).toHaveText(/Open \(\d+\)/);
  await page.getByTestId('filter-search-input').fill(reference);
  await expect(page.getByTestId('assigned-requests-row')).toHaveCount(1);

  await page.getByTestId('assigned-requests-view-resolved-btn').click();
  await expect(page).toHaveURL(/status=Resolved/);
  await expect(page.getByTestId('assigned-requests-no-match-card')).toBeVisible();

  await page.getByTestId('assigned-requests-view-new-btn').click();
  await expect(page.getByTestId('assigned-requests-view-new-btn')).toHaveAttribute('aria-selected', 'true');
  await expect(page.getByTestId('assigned-requests-row')).toContainText(reference);
});
