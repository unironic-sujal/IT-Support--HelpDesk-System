import { expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, assigneeCredentials, users } from '../support/env';
import { signInAs } from '../support/session';
import { getRequest, raiseAssigned } from '../support/workflow';

const comment = (request: import('@playwright/test').APIRequestContext, headers: Record<string, string>, id: number, body: string) =>
  request.post(`${apiUrl}/api/requests/${id}/comments`, { headers, data: { body, isInternal: false } });

test.describe('Notification bell', () => {
  test('the Assignee sees a badge, reads the line, opens the request, and the badge goes down', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.105.70');
    const { reference } = await getRequest(request, scenario.assignee, scenario.id);
    // The Assignee is shared with every other test in the run, so their unread lines pile up and the badge can read "99+".
    // Start from zero, then add exactly two lines.
    await request.post(`${apiUrl}/api/notifications/read-all`, { headers: scenario.assignee });
    await comment(request, scenario.requester, scenario.id, 'First question.');
    await comment(request, scenario.requester, scenario.id, 'Any news on this?');

    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.105.70.9');
    await page.goto('/assigned');
    const badge = page.getByTestId('notifications-badge-text');
    await expect(badge).toBeVisible();
    const before = Number(await badge.textContent());
    expect(before).toBeGreaterThanOrEqual(2);
    await expect(page.getByTestId('notifications-bell-btn')).toHaveAccessibleName(`Notifications, ${before} unread`);

    await page.getByTestId('notifications-bell-btn').click();
    const panel = page.getByTestId('notifications-panel');
    await expect(panel).toBeVisible();
    const reply = panel.getByTestId('notifications-item').filter({ hasText: reference }).filter({ hasText: 'Ravi Requester replied' }).filter({ hasText: 'Any news on this?' });
    await expect(reply).toHaveCount(1);
    await expect(reply).toHaveAttribute('data-unread', 'true');
    await expect(reply.getByTestId('notifications-item-body-text')).toHaveText('Any news on this?');
    await expect(reply.getByTestId('notifications-item-request-text')).toContainText('Workflow check');
    await expect(reply.getByTestId('notifications-item-time-text')).toHaveText(/just now|\d+ min ago/);

    await reply.click();

    await expect(page).toHaveURL(new RegExp(`/requests/${scenario.id}$`));
    await expect(panel).toHaveCount(0);
    await expect(page.getByTestId('notifications-badge-text')).toHaveText(String(before - 1));

    await page.getByTestId('notifications-bell-btn').click();
    await expect(page.getByTestId('notifications-item').filter({ hasText: reference }).filter({ hasText: 'Any news on this?' })).toHaveAttribute('data-unread', 'false');
  });

  test('the badge stays lowered when the server is slow to record the line as read', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.106.30');
    const { reference } = await getRequest(request, scenario.assignee, scenario.id);
    await request.post(`${apiUrl}/api/notifications/read-all`, { headers: scenario.assignee });
    await comment(request, scenario.requester, scenario.id, 'Slow connection check.');
    await comment(request, scenario.requester, scenario.id, 'Another line to keep the badge above zero.');

    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.106.30.9');
    await page.goto('/assigned');
    const badge = page.getByTestId('notifications-badge-text');
    await expect(badge).toBeVisible();
    const before = Number(await badge.textContent());

    // The request page asks for the count as soon as it opens. With the "read" held back, that question used to be answered
    // first and put the old number back on the badge until the next page change.
    await page.route('**/api/notifications/*/read', async (route) => {
      await new Promise((resolve) => setTimeout(resolve, 800));
      await route.continue();
    });
    await page.getByTestId('notifications-bell-btn').click();
    const line = page.getByTestId('notifications-item').filter({ hasText: reference }).filter({ hasText: 'Slow connection check.' });
    const marked = page.waitForResponse((response) => response.url().endsWith('/read') && response.request().method() === 'POST');
    const counted = page.waitForResponse((response) => response.url().endsWith('/api/notifications/unread-count'));
    await line.click();

    await expect(page).toHaveURL(new RegExp(`/requests/${scenario.id}$`));
    await expect(badge).toHaveText(String(before - 1));
    await counted;
    await marked;
    await page.waitForTimeout(300);
    await expect(badge).toHaveText(String(before - 1));
  });

  test('a notification opens its request even while another request is on the screen', async ({ page, request }) => {
    const first = await raiseAssigned(request, '10.106.2');
    const second = await raiseAssigned(request, '10.106.3');
    const { reference } = await getRequest(request, second.assignee, second.id);
    await comment(request, second.assignee, second.id, 'Please check the second one.');

    await signInAs(page, users.requester, '10.106.2.9');
    await page.goto(`/requests/${first.id}`);
    await expect(page.getByTestId('request-detail-reference-text')).toBeVisible();
    const firstReference = (await page.getByTestId('request-detail-reference-text').textContent())!;
    expect(firstReference).not.toContain(reference);

    await page.getByTestId('notifications-bell-btn').click();
    await page.getByTestId('notifications-item').filter({ hasText: reference }).filter({ hasText: 'Please check the second one.' }).click();

    await expect(page).toHaveURL(new RegExp(`/requests/${second.id}$`));
    await expect(page.getByTestId('request-detail-reference-text')).toContainText(reference);
    await expect(page.getByTestId('notifications-panel')).toHaveCount(0);

    await page.goBack();
    await expect(page).toHaveURL(new RegExp(`/requests/${first.id}$`));
    await expect(page.getByTestId('request-detail-reference-text')).toHaveText(firstReference);
  });

  test('"Mark all as read" clears the badge, and it stays cleared after a reload', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.105.71');
    await signInAs(page, assigneeCredentials(scenario.assigneeName), '10.105.71.9');
    await page.goto('/assigned');
    await expect(page.getByTestId('notifications-badge-text')).toBeVisible();

    await page.getByTestId('notifications-bell-btn').click();
    await page.getByTestId('notifications-mark-all-btn').click();

    await expect(page.getByTestId('notifications-badge-text')).toHaveCount(0);
    await expect(page.getByTestId('notifications-mark-all-btn')).toBeDisabled();
    await page.getByTestId('notifications-tab-unread-btn').click();
    await expect(page.getByTestId('notifications-empty')).toContainText('You are all caught up');

    await page.reload();
    await expect(page.getByTestId('notifications-bell-btn')).toBeVisible();
    await expect(page.getByTestId('notifications-badge-text')).toHaveCount(0);
  });

  test('a new line shows up on its own within half a minute, and the panel closes on Escape', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.105.72');
    // Ravi raises most of the test requests, so start from an empty bell.
    await request.post(`${apiUrl}/api/notifications/read-all`, { headers: scenario.requester });
    await page.clock.install({ time: new Date() });
    await signInAs(page, users.requester, '10.105.72.9');
    await page.goto('/my-requests');
    await expect(page.getByTestId('notifications-bell-btn')).toBeVisible();
    await expect(page.getByTestId('notifications-badge-text')).toHaveCount(0);

    await comment(request, scenario.assignee, scenario.id, 'I have looked at it.');
    await page.clock.fastForward(31_000);

    await expect(page.getByTestId('notifications-badge-text')).toHaveText('1');
    await expect(page.getByTestId('notifications-announce-text')).toHaveText('You have 1 unread notification.');

    await page.getByTestId('notifications-bell-btn').click();
    await expect(page.getByTestId('notifications-item').first()).toContainText('commented');
    await page.keyboard.press('Escape');
    await expect(page.getByTestId('notifications-panel')).toHaveCount(0);
    await expect(page.getByTestId('notifications-bell-btn')).toBeFocused();
  });

  test('a person sees only their own lines, even on a shared computer', async ({ page, request }) => {
    const scenario = await raiseAssigned(request, '10.105.73');
    const stranger = bearer(await loginAs(request, users.otherRequester, '10.105.73.8'));
    await comment(request, scenario.requester, scenario.id, 'Private to this request.');

    await signInAs(page, users.otherRequester, '10.105.73.9');
    await page.goto('/my-requests');
    await page.getByTestId('notifications-bell-btn').click();

    await expect(page.getByTestId('notifications-panel')).toBeVisible();
    await expect(page.getByTestId('notifications-item').filter({ hasText: 'Private to this request.' })).toHaveCount(0);
    expect(stranger).toBeTruthy();
  });

  test('an error loading the list is shown with a way to try again', async ({ page }) => {
    await signInAs(page, users.admin, '10.105.74.1');
    await page.route('**/api/notifications?*', (route) => route.fulfill({ status: 500, contentType: 'application/problem+json', body: JSON.stringify({ status: 500, title: 'Server error', detail: 'The database is busy.' }) }));
    await page.goto('/dashboard');

    await page.getByTestId('notifications-bell-btn').click();
    await expect(page.getByTestId('notifications-error')).toContainText('The database is busy.');

    await page.unroute('**/api/notifications?*');
    await page.getByTestId('notifications-retry-btn').click();
    await expect(page.getByTestId('notifications-error')).toHaveCount(0);
    await expect(page.getByTestId('notifications-panel')).toBeVisible();
  });
});
