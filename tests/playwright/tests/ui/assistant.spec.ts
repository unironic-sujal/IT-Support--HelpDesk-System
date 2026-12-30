import { Page, expect, test } from '@playwright/test';
import { apiUrl, assigneeCredentials, users } from '../support/env';
import { signInAs } from '../support/session';
import { Scenario, raiseAssigned } from '../support/workflow';

/*
 * The AI endpoints allow 20 calls a minute per client, and every browser call in the suite comes from the same address, so most
 * of these tests give the chat an answer of their own instead of asking the server. The server's real answers are checked
 * in tests/api/assistant.spec.ts, and one test here asks for a real one.
 */
async function answerWith(page: Page, scenario: Scenario) {
  const found = await page.request.get(`${apiUrl}/api/requests/${scenario.id}`, { headers: scenario.assignee });
  expect(found.status()).toBe(200);
  const detail = (await found.json()) as { id: number; reference: string; title: string; priority: string };

  await page.route('**/api/ai/assistant', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        text: `Start with ${detail.reference}. It was raised today.`,
        requests: [
          {
            id: detail.id,
            reference: detail.reference,
            title: detail.title,
            status: 'New',
            priority: detail.priority,
            sla: 'OnTrack',
            dueText: 'on track, 1d 2h left',
          },
        ],
        source: 'basic',
        label: 'Basic answer',
        onTopic: true,
      }),
    }),
  );
  return detail;
}

test.describe('Assignee assistant', () => {
  test('is offered to an Assignee on their queue, as the Queue assistant', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.107.20');
    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.107.20.12');
    await page.goto('/assigned');

    await expect(page.getByTestId('assistant-launch-btn')).toBeVisible();
    await page.getByTestId('assistant-launch-btn').click();
    await expect(page.getByTestId('assistant-panel')).toHaveAccessibleName('Queue assistant');
  });

  test('is not the queue assistant for an Admin, who has an assistant of their own', async ({ page }) => {
    await signInAs(page, users.admin, '10.107.21.1');
    await page.goto('/dashboard');

    await expect(page.getByTestId('app-title-text')).toBeVisible();
    await page.getByTestId('assistant-launch-btn').click();
    await expect(page.getByTestId('assistant-panel')).toHaveAccessibleName('Admin assistant');
  });

  test('opens on a greeting and the quick questions, says what it can see, and closes with Escape or its button', async ({
    page,
    request,
  }) => {
    const scenario = await raiseAssigned(request, '10.107.22');
    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.107.22.9');
    await page.goto('/assigned');

    await expect(page.getByTestId('assistant-panel')).toHaveCount(0);
    await page.getByTestId('assistant-launch-btn').click();

    await expect(page.getByTestId('assistant-panel')).toBeVisible();
    await expect(page.getByTestId('assistant-scope-text')).toContainText('Reads only your own requests');
    await expect(page.getByTestId('assistant-greeting')).toBeVisible();
    await expect(page.getByTestId('assistant-quick-btn')).toHaveCount(6);
    await expect(page.getByTestId('assistant-quick-btn').filter({ hasText: 'answered on a request I put on hold' })).toBeVisible();
    await expect(page.getByTestId('assistant-send-btn')).toBeDisabled();
    await expect(page.getByTestId('assistant-privacy-text')).toContainText('hidden before your question reaches an AI model');
    await expect(page.getByTestId('assistant-reset-btn')).toHaveCount(0);

    await page.keyboard.press('Escape');
    await expect(page.getByTestId('assistant-panel')).toHaveCount(0);

    await page.getByTestId('assistant-launch-btn').click();
    await expect(page.getByTestId('assistant-panel')).toBeVisible();
    await page.getByTestId('assistant-close-btn').click();
    await expect(page.getByTestId('assistant-panel')).toHaveCount(0);
  });

  test('a quick question gets a real answer from the server, labelled for what it is', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.107.23');
    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.107.23.9');
    await page.goto('/assigned');
    await page.getByTestId('assistant-launch-btn').click();

    await page.getByTestId('assistant-quick-btn').first().click();

    await expect(page.getByTestId('assistant-message')).toHaveCount(2);
    await expect(page.getByTestId('assistant-message').first()).toHaveAttribute('data-role', 'user');
    await expect(page.getByTestId('assistant-message').nth(1)).toHaveAttribute('data-role', 'assistant');
    await expect(page.getByTestId('assistant-message-text').nth(1)).not.toBeEmpty();
    await expect(page.getByTestId('assistant-label-text')).toHaveText(/^(AI|Basic) answer$/);
    await expect(page.getByTestId('assistant-quick-btn')).toHaveCount(0);
    await expect(page.getByTestId('assistant-thinking-text')).toHaveCount(0);
  });

  test('a typed question is answered in the same chat, and New chat starts again', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.107.24');
    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.107.24.9');
    await answerWith(page, scenario);
    await page.goto('/assigned');
    await page.getByTestId('assistant-launch-btn').click();

    await page.getByTestId('assistant-composer-input').fill('How many requests are overdue?');
    await page.getByTestId('assistant-send-btn').click();
    await expect(page.getByTestId('assistant-message')).toHaveCount(2);
    await expect(page.getByTestId('assistant-message-text').first()).toHaveText('How many requests are overdue?');
    await expect(page.getByTestId('assistant-composer-input')).toHaveValue('');

    await page.getByTestId('assistant-composer-input').fill('And which one first?');
    await page.keyboard.press('Enter');
    await expect(page.getByTestId('assistant-message')).toHaveCount(4);
    await expect(page.getByTestId('assistant-quick-btn')).toHaveCount(0);

    await page.getByTestId('assistant-reset-btn').click();
    await expect(page.getByTestId('assistant-message')).toHaveCount(0);
    await expect(page.getByTestId('assistant-quick-btn')).toHaveCount(6);
  });

  test('shows the requests an answer is about as cards that open the request, and keeps the chat after leaving the page', async ({
    page,
    request,
  }) => {
    const scenario = await raiseAssigned(request, '10.107.25');
    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.107.25.9');
    const detail = await answerWith(page, scenario);
    await page.goto('/assigned');
    await page.getByTestId('assistant-launch-btn').click();
    await page.getByTestId('assistant-quick-btn').first().click();

    await expect(page.getByTestId('assistant-card')).toHaveCount(1);
    await expect(page.getByTestId('assistant-card-reference-text')).toHaveText(detail.reference);
    await expect(page.getByTestId('assistant-card-title-text')).toHaveText(detail.title);
    await expect(page.getByTestId('assistant-card-due-text')).toHaveText('on track, 1d 2h left');

    await page.getByTestId('assistant-card').click();
    await expect(page).toHaveURL(new RegExp(`/requests/${detail.id}$`));
    await expect(page.getByTestId('request-detail-title-text')).toHaveText(detail.title);

    // The chat is kept for the session, so it is still there on the next page.
    await expect(page.getByTestId('assistant-launch-btn')).toBeVisible();
    if ((await page.getByTestId('assistant-panel').count()) === 0) {
      await page.getByTestId('assistant-launch-btn').click();
    }
    await expect(page.getByTestId('assistant-message')).toHaveCount(2);
  });

  test('a failed answer says so and can be tried again', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.107.26');
    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.107.26.9');
    let calls = 0;
    await page.route('**/api/ai/assistant', (route) => {
      calls += 1;
      return calls === 1
        ? route.fulfill({ status: 500, contentType: 'application/json', body: '{}' })
        : route.fulfill({
            status: 200,
            contentType: 'application/json',
            body: JSON.stringify({ text: 'Nothing is overdue.', requests: [], source: 'basic', label: 'Basic answer', onTopic: true }),
          });
    });
    await page.goto('/assigned');
    await page.getByTestId('assistant-launch-btn').click();
    await page.getByTestId('assistant-quick-btn').first().click();

    await expect(page.getByTestId('assistant-error-text')).toContainText('could not answer');
    await page.getByTestId('assistant-retry-btn').click();

    await expect(page.getByTestId('assistant-error')).toHaveCount(0);
    await expect(page.getByTestId('assistant-message-text').last()).toHaveText('Nothing is overdue.');
  });

  test('the chat is gone when the Assignee signs out', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.107.27');
    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.107.27.9');
    await answerWith(page, scenario);
    await page.goto('/assigned');
    await page.getByTestId('assistant-launch-btn').click();
    await page.getByTestId('assistant-quick-btn').first().click();
    await expect(page.getByTestId('assistant-message')).toHaveCount(2);

    const kept = await page.evaluate(() => Object.keys(sessionStorage).filter((key) => key.startsWith('helpdesk.assistant.')));
    expect(kept.length).toBe(1);

    await page.getByTestId('app-logout-btn').click();
    await expect(page).toHaveURL(/\/login/);

    const left = await page.evaluate(() => Object.keys(sessionStorage).filter((key) => key.startsWith('helpdesk.assistant.')));
    expect(left).toEqual([]);
  });
});
