import { expect, test } from '@playwright/test';
import { assigneeCredentials, assigneeNames, users } from '../support/env';
import { signInAs } from '../support/session';
import { getRequest, raiseAssigned } from '../support/workflow';

test('an Assignee asks to reassign, the Admin leaves it once and then gives it to someone else', async ({ page, browser, request }) => {
  test.setTimeout(90_000);
  const s = await raiseAssigned(request, '10.119.1');
  const { reference } = await getRequest(request, s.requester, s.id);
  const nextName = assigneeNames.find((name) => name !== s.assigneeName)!;

  // The Assignee has to say why.
  await signInAs(page, assigneeCredentials(s.assigneeName), '10.119.9.1');
  await page.goto(`/requests/${s.id}`);
  await page.getByTestId('request-ask-reassign-btn').click();
  await page.getByTestId('workflow-confirm-btn').click();
  await expect(page.getByTestId('workflow-panel')).toContainText('is required');
  await page.getByTestId('workflow-message-input').fill('This needs the network team.');
  await page.getByTestId('workflow-confirm-btn').click();
  await expect(page.getByTestId('reassign-ask-title-text')).toContainText('You asked for this request to be reassigned');
  await expect(page.getByTestId('request-ask-reassign-btn')).toHaveCount(0);

  // The Admin finds it in its own view and leaves it, with an answer.
  const adminContext = await browser.newContext();
  const adminPage = await adminContext.newPage();
  await signInAs(adminPage, users.admin, '10.119.9.2');
  await adminPage.goto('/admin/requests');
  await adminPage.getByTestId('all-requests-tab-reassign-btn').click();
  await adminPage.getByTestId('filter-search-input').fill(reference);
  await expect(adminPage.getByTestId('all-requests-row')).toHaveCount(1);
  await expect(adminPage.getByTestId('all-requests-reassign-text')).toHaveText('Asks to reassign');
  await adminPage.getByTestId('all-requests-link').click();
  await expect(adminPage.getByTestId('reassign-ask-reason-text')).toHaveText('This needs the network team.');
  await adminPage.getByTestId('reassign-ask-decline-btn').click();
  await adminPage.getByTestId('workflow-message-input').fill('Please try the firmware first.');
  await adminPage.getByTestId('workflow-confirm-btn').click();
  await expect(adminPage.getByTestId('reassign-ask-card')).toHaveCount(0);

  // The Assignee reads the answer and asks again.
  await page.reload();
  await expect(page.getByTestId('request-history-card')).toContainText('Please try the firmware first.');
  await page.getByTestId('request-ask-reassign-btn').click();
  await page.getByTestId('workflow-message-input').fill('The firmware is fine. It is the switch.');
  await page.getByTestId('workflow-confirm-btn').click();
  await expect(page.getByTestId('reassign-ask-card')).toBeVisible();

  // This time the Admin gives it to someone else, from the button that leads to the list.
  await adminPage.reload();
  await adminPage.getByTestId('reassign-ask-choose-btn').click();
  await expect(adminPage.getByTestId('assign-select')).toBeFocused();
  await expect(adminPage.getByTestId('assign-select')).toBeInViewport();
  const option = await adminPage.getByTestId('assign-select').locator('option', { hasText: nextName }).textContent();
  await adminPage.getByTestId('assign-select').selectOption({ label: option!.trim() });
  await adminPage.getByTestId('assign-btn').click();
  await expect(adminPage.getByTestId('request-detail-assignee-text')).toHaveText(nextName);
  await expect(adminPage.getByTestId('reassign-ask-card')).toHaveCount(0);
  await adminContext.close();

  // The requester sees who has it, and nothing about the asking.
  const requesterContext = await browser.newContext();
  const requesterPage = await requesterContext.newPage();
  await signInAs(requesterPage, users.requester, '10.119.9.3');
  await requesterPage.goto(`/requests/${s.id}`);
  await expect(requesterPage.getByTestId('request-history-card')).toContainText(`Reassigned from ${s.assigneeName} to ${nextName}`);
  await expect(requesterPage.getByTestId('request-history-card')).not.toContainText('Asked to reassign');
  await expect(requesterPage.getByTestId('reassign-ask-card')).toHaveCount(0);
  await requesterContext.close();
});

test('an Assignee can take the question back', async ({ page, request }) => {
  const s = await raiseAssigned(request, '10.119.2');
  await signInAs(page, assigneeCredentials(s.assigneeName), '10.119.9.4');
  await page.goto(`/requests/${s.id}`);
  await page.getByTestId('request-ask-reassign-btn').click();
  await page.getByTestId('workflow-message-input').fill('I am away from tomorrow.');
  await page.getByTestId('workflow-confirm-btn').click();

  await page.getByTestId('reassign-ask-withdraw-btn').click();

  await expect(page.getByTestId('reassign-ask-card')).toHaveCount(0);
  await expect(page.getByTestId('request-ask-reassign-btn')).toBeVisible();
  await expect(page.getByTestId('request-history-card')).toContainText('No longer asks to reassign');
});
