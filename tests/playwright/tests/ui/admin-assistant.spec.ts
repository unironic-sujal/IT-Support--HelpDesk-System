import { Page, expect, test } from '@playwright/test';
import { users } from '../support/env';
import { signInAs } from '../support/session';

/*
 * The AI endpoints allow 20 calls a minute per client, and every browser call in the suite comes from the same address, so most
 * of these tests give the chat an answer of their own instead of asking the server. The server's real answers are checked
 * in tests/api/admin-assistant.spec.ts, and one test here asks for a real one.
 */
interface Link {
  label: string;
  path: string;
  query: Record<string, string>;
}

async function answerWith(page: Page, links: Link[], checked: string[] = []) {
  await page.route('**/api/ai/admin-assistant', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        text: 'Here is what I found. Open the screen below to see it.',
        requests: [],
        links,
        checked,
        source: 'ai',
        label: 'AI answer',
        onTopic: true,
      }),
    }),
  );
}

async function attentionIs(page: Page, items: { severity: string; text: string; link: Link | null }[]) {
  await page.route('**/api/ai/admin-assistant/attention*', (route) =>
    route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(items) }),
  );
}

async function ask(page: Page, text: string) {
  await page.getByTestId('assistant-composer-input').fill(text);
  await page.keyboard.press('Enter');
}

test.describe('Admin assistant', () => {
  test('is offered to an Admin on their pages as the Admin assistant, with the questions to start with and what it cannot do', async ({
    page,
  }) => {
    await signInAs(page, users.admin, '10.108.30.1');
    await page.goto('/admin/requests');

    await expect(page.getByTestId('assistant-launch-btn')).toBeVisible();
    await page.getByTestId('assistant-launch-btn').click();
    await expect(page.getByTestId('assistant-panel')).toHaveAccessibleName('Admin assistant');
    await expect(page.getByTestId('assistant-scope-text')).toContainText('everything on the Admin side');
    await expect(page.getByTestId('assistant-scope-text')).toContainText('cannot change anything');
    await expect(page.getByTestId('assistant-quick-btn')).toHaveCount(6);
    await expect(page.getByTestId('assistant-send-btn')).toBeDisabled();
  });

  test('shows what needs attention when the chat is empty, and a link on an item opens that list already narrowed', async ({ page }) => {
    await signInAs(page, users.admin, '10.108.31.1');
    await attentionIs(page, [
      {
        severity: 'high',
        text: '3 open requests have no Assignee.',
        link: { label: 'All Requests: Unassigned', path: '/admin/requests', query: { view: 'Unassigned' } },
      },
      { severity: 'medium', text: '1 request is at risk of missing its target.', link: null },
    ]);
    await page.goto('/dashboard');
    await page.getByTestId('assistant-launch-btn').click();

    await expect(page.getByTestId('assistant-attention-item')).toHaveCount(2);
    await expect(page.getByTestId('assistant-attention-item').first()).toContainText('Urgent');
    await expect(page.getByTestId('assistant-attention-link')).toHaveCount(1);
    await page.getByTestId('assistant-attention-link').click();

    await expect(page).toHaveURL(/\/admin\/requests\?view=Unassigned$/);
    await expect(page.getByTestId('all-requests-tab-unassigned-btn')).toHaveAttribute('aria-selected', 'true');
    // The panel stays beside the page on a wide screen.
    await expect(page.getByTestId('assistant-panel')).toBeVisible();
  });

  test('says so when nothing needs attention, and the attention list goes once something is asked', async ({ page }) => {
    await signInAs(page, users.admin, '10.108.32.1');
    await attentionIs(page, []);
    await answerWith(page, []);
    await page.goto('/dashboard');
    await page.getByTestId('assistant-launch-btn').click();

    await expect(page.getByTestId('assistant-attention-empty-text')).toContainText('Nothing stands out');

    await ask(page, 'How are we doing?');
    await expect(page.getByTestId('assistant-message')).toHaveCount(2);
    await expect(page.getByTestId('assistant-attention')).toHaveCount(0);
  });

  test('says the list could not be loaded when it fails, and the chat still works', async ({ page }) => {
    await signInAs(page, users.admin, '10.108.33.1');
    await page.route('**/api/ai/admin-assistant/attention*', (route) =>
      route.fulfill({ status: 500, contentType: 'application/json', body: '{}' }),
    );
    await answerWith(page, []);
    await page.goto('/dashboard');
    await page.getByTestId('assistant-launch-btn').click();

    await expect(page.getByTestId('assistant-attention-failed-text')).toContainText('could not be loaded');
    await page.getByTestId('assistant-quick-btn').first().click();
    await expect(page.getByTestId('assistant-message')).toHaveCount(2);
  });

  test('shows the screens an answer points to, with what was looked at, and a link works from the page it points to', async ({ page }) => {
    await signInAs(page, users.admin, '10.108.34.1');
    await attentionIs(page, []);
    await answerWith(
      page,
      [
        { label: 'All Requests: Overdue', path: '/admin/requests', query: { view: 'Overdue' } },
        { label: 'Users: locked', path: '/admin/users', query: { status: 'locked' } },
      ],
      ['requests: sla Overdue; limit 25', 'users: state locked'],
    );
    await page.goto('/admin/requests');
    await page.getByTestId('assistant-launch-btn').click();
    await ask(page, 'Who is behind, and who is locked out?');

    await expect(page.getByTestId('assistant-link')).toHaveCount(2);
    await expect(page.getByTestId('assistant-checked-summary')).toContainText('What I looked at (2)');
    await page.getByTestId('assistant-checked-summary').click();
    await expect(page.getByTestId('assistant-checked-item')).toHaveText(['requests: sla Overdue; limit 25', 'users: state locked']);

    // The same page, another filter: the list follows the link without a reload.
    await page.getByTestId('assistant-link').first().click();
    await expect(page).toHaveURL(/\/admin\/requests\?view=Overdue$/);
    await expect(page.getByTestId('all-requests-tab-overdue-btn')).toHaveAttribute('aria-selected', 'true');

    // Another page: it opens already narrowed.
    await page.getByTestId('assistant-link').nth(1).click();
    await expect(page).toHaveURL(/\/admin\/users\?status=locked$/);
    await expect(page.getByTestId('users-status-select')).toHaveValue('locked');
    await expect(page.getByTestId('assistant-panel')).toBeVisible();
  });

  test('a link to the trends opens that tab of the dashboard', async ({ page }) => {
    await signInAs(page, users.admin, '10.108.40.1');
    await attentionIs(page, [
      {
        severity: 'medium',
        text: 'Satisfaction is low: 2.0 of 5 from 4 ratings in the last 14 days.',
        link: { label: 'Dashboard Trends', path: '/dashboard/trends', query: {} },
      },
    ]);
    await page.goto('/dashboard');
    await page.getByTestId('assistant-launch-btn').click();

    await page.getByTestId('assistant-attention-link').click();

    await expect(page).toHaveURL(/\/dashboard\/trends$/);
    await expect(page.getByTestId('digest-card')).toBeVisible();
  });

  test('the same link works again after the filter was changed by hand', async ({ page }) => {
    await signInAs(page, users.admin, '10.108.35.1');
    await attentionIs(page, []);
    await answerWith(page, [{ label: 'Users: locked', path: '/admin/users', query: { status: 'locked' } }]);
    await page.goto('/admin/users');
    await page.getByTestId('assistant-launch-btn').click();
    await ask(page, 'Who is locked out?');

    await page.getByTestId('assistant-link').click();
    await expect(page.getByTestId('users-status-select')).toHaveValue('locked');
    await page.getByTestId('users-status-select').selectOption('active');
    await expect(page).toHaveURL(/\/admin\/users\?status=active$/);

    await page.getByTestId('assistant-link').click();
    await expect(page.getByTestId('users-status-select')).toHaveValue('locked');
  });

  test('the Users page and the audit log open narrowed by their own address, so a link can be shared', async ({ page }) => {
    await signInAs(page, users.admin, '10.108.36.1');

    await page.goto('/admin/users?role=Assignee&status=active');
    await expect(page.getByTestId('users-role-select')).toHaveValue('Assignee');
    await expect(page.getByTestId('users-status-select')).toHaveValue('active');
    await expect(page.getByTestId('users-row').first()).toBeVisible();
    for (const role of await page.getByTestId('users-role-text').allTextContents()) {
      expect(role.trim()).toBe('Assignee');
    }

    await page.goto('/admin/audit?action=UserCreated');
    await expect(page.getByTestId('audit-action-select')).toHaveValue('UserCreated');
  });

  test('closes the chat after a link on a narrow screen, where it would cover the page', async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 800 });
    await signInAs(page, users.admin, '10.108.37.1');
    await attentionIs(page, [
      {
        severity: 'high',
        text: '3 open requests have no Assignee.',
        link: { label: 'All Requests: Unassigned', path: '/admin/requests', query: { view: 'Unassigned' } },
      },
    ]);
    await page.goto('/dashboard');
    await page.getByTestId('assistant-launch-btn').click();

    await page.getByTestId('assistant-attention-link').click();

    await expect(page).toHaveURL(/\/admin\/requests\?view=Unassigned$/);
    await expect(page.getByTestId('assistant-panel')).toHaveCount(0);
  });

  test('a quick question gets a real answer from the server, labelled for what it is', async ({ page }) => {
    await signInAs(page, users.admin, '10.108.38.1');
    await page.goto('/dashboard');
    await page.getByTestId('assistant-launch-btn').click();

    await page.getByTestId('assistant-quick-btn').first().click();

    await expect(page.getByTestId('assistant-message')).toHaveCount(2);
    await expect(page.getByTestId('assistant-message').first()).toHaveAttribute('data-role', 'user');
    await expect(page.getByTestId('assistant-message-text').nth(1)).not.toBeEmpty();
    await expect(page.getByTestId('assistant-label-text')).toHaveText(/^(AI|Basic) answer$/);
    await expect(page.getByTestId('assistant-thinking-text')).toHaveCount(0);
  });

  test('keeps the chat while the Admin moves between pages', async ({ page }) => {
    await signInAs(page, users.admin, '10.108.39.1');
    await attentionIs(page, []);
    await answerWith(page, []);
    await page.goto('/dashboard');
    await page.getByTestId('assistant-launch-btn').click();
    await ask(page, 'How are we doing?');
    await expect(page.getByTestId('assistant-message')).toHaveCount(2);

    await page.getByTestId('nav-assignee-routing-link').click();
    await expect(page).toHaveURL(/\/admin\/routing/);
    await expect(page.getByTestId('assistant-message')).toHaveCount(2);
  });
});
