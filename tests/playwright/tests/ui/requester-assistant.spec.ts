import { Page, expect, test } from '@playwright/test';
import { apiUrl, users } from '../support/env';
import { signInAs } from '../support/session';
import { Scenario, raiseAssigned } from '../support/workflow';

/*
 * The AI endpoints allow 20 calls a minute per client, and every browser call in the suite comes from the same address, so most
 * of these tests give the chat an answer of their own instead of asking the server. The server's real answers are checked
 * in tests/api/requester-assistant.spec.ts, and one test here asks for a real one.
 */
async function answerWith(page: Page, scenario: Scenario) {
  const found = await page.request.get(`${apiUrl}/api/requests/${scenario.id}`, { headers: scenario.requester });
  expect(found.status()).toBe(200);
  const detail = (await found.json()) as { id: number; reference: string; title: string; priority: string };

  await page.route('**/api/ai/requester-assistant', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        text: `${detail.reference} is with support. Nothing is needed from you.`,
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

test.describe('Requester assistant', () => {
  test('is offered to a Requester on their pages as the Request assistant, and steps aside on the New request page', async ({ page }) => {
    await signInAs(page, users.requester, '10.107.50.1');
    await page.goto('/my-requests');

    await expect(page.getByTestId('assistant-launch-btn')).toBeVisible();
    await page.getByTestId('assistant-launch-btn').click();
    await expect(page.getByTestId('assistant-panel')).toHaveAccessibleName('Request assistant');
    await expect(page.getByTestId('assistant-scope-text')).toContainText('your own requests and approvals');
    await expect(page.getByTestId('assistant-quick-btn')).toHaveCount(6);
    await expect(page.getByTestId('assistant-send-btn')).toBeDisabled();

    // The New request page has a chat of its own, so the button is not there.
    await page.goto('/requests/new');
    await expect(page.getByTestId('intake-chat')).toBeVisible();
    await expect(page.getByTestId('assistant-launch-btn')).toHaveCount(0);
  });

  test('a quick question gets a real answer from the server, labelled for what it is', async ({ page, request }) => {
    await raiseAssigned(request, '10.107.51');
    await signInAs(page, users.requester, '10.107.51.9');
    await page.goto('/my-requests');
    await page.getByTestId('assistant-launch-btn').click();

    await page.getByTestId('assistant-quick-btn').nth(1).click();

    await expect(page.getByTestId('assistant-message')).toHaveCount(2);
    await expect(page.getByTestId('assistant-message').first()).toHaveAttribute('data-role', 'user');
    await expect(page.getByTestId('assistant-message-text').nth(1)).not.toBeEmpty();
    await expect(page.getByTestId('assistant-label-text')).toHaveText(/^(AI|Basic) answer$/);
    await expect(page.getByTestId('assistant-thinking-text')).toHaveCount(0);
  });

  test('shows the requests an answer is about as cards that open the request, and keeps the chat after leaving the page', async ({
    page,
    request,
  }) => {
    const scenario = await raiseAssigned(request, '10.107.52');
    await signInAs(page, users.requester, '10.107.52.9');
    const detail = await answerWith(page, scenario);
    await page.goto('/my-requests');
    await page.getByTestId('assistant-launch-btn').click();
    await page.getByTestId('assistant-composer-input').fill('Where is my laptop request?');
    await page.keyboard.press('Enter');

    await expect(page.getByTestId('assistant-card')).toHaveCount(1);
    await expect(page.getByTestId('assistant-card-reference-text')).toHaveText(detail.reference);
    await expect(page.getByTestId('assistant-card-title-text')).toHaveText(detail.title);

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

  test('a Requester who wants something new gets a button under the answer that opens the New request page', async ({ page }) => {
    await signInAs(page, users.requester, '10.107.55.9');
    let calls = 0;
    await page.route('**/api/ai/requester-assistant', (route) => {
      calls += 1;
      const wantsSomethingNew = calls === 1;
      return route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          text: wantsSomethingNew ? 'I cannot raise a request myself, but it takes a minute: use the button below.' : 'Nothing needs you.',
          requests: [],
          source: 'basic',
          label: 'Basic answer',
          onTopic: true,
          suggestNewRequest: wantsSomethingNew,
        }),
      });
    });
    await page.goto('/my-requests');
    await page.getByTestId('assistant-launch-btn').click();
    await page.getByTestId('assistant-composer-input').fill('my pc is not working');
    await page.keyboard.press('Enter');

    await expect(page.getByTestId('assistant-new-request-link')).toBeVisible();
    await expect(page.getByTestId('assistant-new-request-link')).toHaveAttribute('href', '/requests/new');

    // An answer about the requests the person already has offers nothing new.
    await page.getByTestId('assistant-composer-input').fill('Do I need to do anything?');
    await page.keyboard.press('Enter');
    await expect(page.getByTestId('assistant-message-text').last()).toHaveText('Nothing needs you.');
    await expect(page.getByTestId('assistant-new-request-link')).toHaveCount(1);

    await page.getByTestId('assistant-new-request-link').click();
    await expect(page).toHaveURL(/\/requests\/new$/);
    await expect(page.getByTestId('intake-chat')).toBeVisible();
    await expect(page.getByTestId('assistant-panel')).toHaveCount(0);
    await expect(page.getByTestId('assistant-launch-btn')).toHaveCount(0);
  });

  test('a failed answer says so and can be tried again, and New chat starts again', async ({ page }) => {
    await signInAs(page, users.requester, '10.107.53.9');
    let calls = 0;
    await page.route('**/api/ai/requester-assistant', (route) => {
      calls += 1;
      return calls === 1
        ? route.fulfill({ status: 500, contentType: 'application/json', body: '{}' })
        : route.fulfill({
            status: 200,
            contentType: 'application/json',
            body: JSON.stringify({ text: 'Nothing needs you.', requests: [], source: 'basic', label: 'Basic answer', onTopic: true }),
          });
    });
    await page.goto('/my-requests');
    await page.getByTestId('assistant-launch-btn').click();
    await page.getByTestId('assistant-quick-btn').first().click();

    await expect(page.getByTestId('assistant-error-text')).toContainText('could not answer');
    await page.getByTestId('assistant-retry-btn').click();
    await expect(page.getByTestId('assistant-error')).toHaveCount(0);
    await expect(page.getByTestId('assistant-message-text').last()).toHaveText('Nothing needs you.');

    await page.getByTestId('assistant-reset-btn').click();
    await expect(page.getByTestId('assistant-message')).toHaveCount(0);
    await expect(page.getByTestId('assistant-quick-btn')).toHaveCount(6);
  });

  test('the chat is gone when the Requester signs out', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.107.54');
    await signInAs(page, users.requester, '10.107.54.9');
    await answerWith(page, scenario);
    await page.goto('/my-requests');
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
