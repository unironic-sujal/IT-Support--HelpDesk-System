import { APIRequestContext, expect, test } from '@playwright/test';
import { apiUrl, assigneeCredentials, users } from '../support/env';
import { signInAs } from '../support/session';
import { Scenario, raiseAssigned } from '../support/workflow';

async function write(request: APIRequestContext, headers: Record<string, string>, id: number, body: string) {
  const response = await request.post(`${apiUrl}/api/requests/${id}/comments`, { headers, data: { body, isInternal: false } });
  expect(response.status()).toBe(201);
}

async function talk(request: APIRequestContext, scenario: Scenario) {
  await write(request, scenario.requester, scenario.id, 'It still does not start after the restart.');
  await write(request, scenario.assignee, scenario.id, 'Please tell me the asset tag on the back of the laptop.');
  await write(request, scenario.requester, scenario.id, 'It is on the sticker next to the vent.');
}

test.describe('Catch me up and draft a reply on the request page', () => {
  test('the Assignee catches up on a conversation, and the summary goes when a new message arrives', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.106.96');
    await talk(request, scenario);
    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.106.96.9');
    await page.goto(`/requests/${scenario.id}`);

    await expect(page.getByTestId('comment-item')).toHaveCount(3);
    await expect(page.getByTestId('catch-up-summary')).toHaveCount(0);
    await page.getByTestId('catch-up-btn').click();

    await expect(page.getByTestId('catch-up-summary')).toBeVisible();
    await expect(page.getByTestId('catch-up-line-text').first()).not.toBeEmpty();
    await expect(page.getByTestId('catch-up-label-text')).toContainText('summary');
    await expect(page.getByTestId('catch-up-basis-text')).toContainText('3 messages');

    // A summary describes the conversation as it was: a new message makes it stale, so it is taken away.
    await page.getByTestId('comment-input').fill('Thanks, I will collect it today.');
    await page.getByTestId('post-comment-btn').click();
    await expect(page.getByTestId('comment-item')).toHaveCount(4);
    await expect(page.getByTestId('catch-up-summary')).toHaveCount(0);
  });

  test('a conversation shorter than three messages is not offered a catch-up', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.106.97');
    await write(request, scenario.requester, scenario.id, 'It still does not start.');
    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.106.97.9');
    await page.goto(`/requests/${scenario.id}`);

    await expect(page.getByTestId('comment-item')).toHaveCount(1);
    await expect(page.getByTestId('catch-up-btn')).toHaveCount(0);
    // The draft is offered all the same.
    await expect(page.getByTestId('reply-draft-toggle-btn')).toBeVisible();
  });

  test('the Assignee drafts a reply, edits it, and posts it as a public reply', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.106.98');
    await talk(request, scenario);
    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.106.98.9');
    await page.goto(`/requests/${scenario.id}`);

    await expect(page.getByTestId('comment-input')).toHaveValue('');
    await page.getByTestId('reply-draft-toggle-btn').click();
    await page.getByTestId('reply-draft-hint-input').fill('ask them to leave it plugged in overnight');
    await page.getByTestId('reply-draft-write-btn').click();

    // Asking changes nothing on the request: the draft is only put in the box, for the person to read.
    await expect(page.getByTestId('comment-draft-note-text')).toContainText('draft');
    await expect(page.getByTestId('comment-input')).toHaveValue(/^Hi Ravi,\n\n[\s\S]+\n\nThanks,\n\S+$/);
    await expect(page.getByTestId('comment-item')).toHaveCount(3);

    const text = await page.getByTestId('comment-input').inputValue();
    await page.getByTestId('comment-input').fill(`${text}\n\nP.S. Reply here if it still fails.`);
    await page.getByTestId('post-comment-btn').click();

    await expect(page.getByTestId('comment-item')).toHaveCount(4);
    await expect(page.getByTestId('comment-body-text').last()).toContainText('P.S. Reply here if it still fails.');
    await expect(page.getByTestId('comment-internal-chip')).toHaveCount(0);
    await expect(page.getByTestId('comment-draft-note-text')).toHaveCount(0);
    await expect(page.getByTestId('comment-input')).toHaveValue('');
  });

  test('a draft is not put over words the person has already written, and is gone from the internal note tab', async ({
    page,
    request,
  }) => {
    const scenario = await raiseAssigned(request, '10.106.99');
    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.106.99.9');
    await page.goto(`/requests/${scenario.id}`);

    await page.getByTestId('comment-input').fill('My own reply.');
    await page.getByTestId('reply-draft-toggle-btn').click();
    await expect(page.getByTestId('reply-draft-blocked-text')).toBeVisible();
    await expect(page.getByTestId('reply-draft-write-btn')).toBeDisabled();

    await page.getByTestId('comment-input').fill('');
    await expect(page.getByTestId('reply-draft-write-btn')).toBeEnabled();

    await page.getByTestId('comment-internal-tab-btn').click();
    await expect(page.getByTestId('reply-draft-toggle-btn')).toHaveCount(0);
  });

  test('the Admin gets the catch-up and the draft too', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.106.100');
    await talk(request, scenario);
    await signInAs(page, users.admin, '10.106.100.9');
    await page.goto(`/requests/${scenario.id}`);

    await expect(page.getByTestId('catch-up-btn')).toBeVisible();
    await expect(page.getByTestId('reply-draft-toggle-btn')).toBeVisible();
  });

  test('a catch-up or a draft that fails says so and leaves the conversation to read and the box to write in', async ({
    page,
    request,
  }) => {
    const scenario = await raiseAssigned(request, '10.106.101');
    await talk(request, scenario);
    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.106.101.9');
    const failure = { status: 500, contentType: 'application/json', body: JSON.stringify({ status: 500, title: 'Error', traceId: 't' }) };
    await page.route('**/catch-up', (route) => route.fulfill(failure));
    await page.route('**/reply-draft', (route) => route.fulfill(failure));
    await page.goto(`/requests/${scenario.id}`);

    await page.getByTestId('catch-up-btn').click();
    await expect(page.getByTestId('catch-up-note-text')).toContainText('could not be made');
    await expect(page.getByTestId('comment-item')).toHaveCount(3);

    await page.getByTestId('reply-draft-toggle-btn').click();
    await page.getByTestId('reply-draft-write-btn').click();
    await expect(page.getByTestId('reply-draft-note-text')).toContainText('could not be made');
    await expect(page.getByTestId('comment-input')).toBeEnabled();
    await expect(page.getByTestId('comment-input')).toHaveValue('');
  });

  test('a Requester never sees the catch-up or the draft', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.106.102');
    await talk(request, scenario);
    await signInAs(page, users.requester, '10.106.102.9');

    await page.goto(`/requests/${scenario.id}`);

    await expect(page.getByTestId('comment-item')).toHaveCount(3);
    await expect(page.getByTestId('catch-up-btn')).toHaveCount(0);
    await expect(page.getByTestId('reply-draft-toggle-btn')).toHaveCount(0);
  });
});
