import { APIRequestContext, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { SubCategory } from '../support/data';
import { apiUrl, users } from '../support/env';
import { signInAs } from '../support/session';

function isoDate(daysFromToday: number): string {
  const date = new Date();
  date.setUTCDate(date.getUTCDate() + daysFromToday);
  return date.toISOString().slice(0, 10);
}

/** Raises a three-month VPN request as the given user and returns its id and (unique) title. */
async function raiseVpn(request: APIRequestContext, credentials: { email: string; password: string }, ip: string) {
  const headers = bearer(await loginAs(request, credentials, ip));
  const title = `VPN for the audit ${Date.now()}-${Math.floor(Math.random() * 1000)}`;
  const response = await request.post(`${apiUrl}/api/requests`, {
    headers,
    data: {
      title,
      description: 'I need to reach the finance share during the audit.',
      subCategoryId: SubCategory.Vpn,
      vpnStartDate: isoDate(7),
      vpnDurationMonths: 3,
      vpnReason: 'Quarterly audit that needs the finance share.',
    },
  });
  expect(response.status()).toBe(201);
  const created = (await response.json()) as { id: number; reference: string };
  return { id: created.id, reference: created.reference, title };
}

test('the manager sees the menu link with a count, approves from Pending Approvals and the request is assigned', async ({ page, request }) => {
  const vpn = await raiseVpn(request, users.requester, '10.100.20.1');

  await signInAs(page, users.manager, '10.100.20.2');
  await page.goto('/my-requests');
  await expect(page.getByTestId('nav-pending-approvals-link')).toBeVisible();
  await expect(page.getByTestId('nav-pending-approvals-link-count')).not.toHaveText('0');

  await page.getByTestId('nav-pending-approvals-link').click();
  await expect(page).toHaveURL(/\/approvals$/);
  await expect(page.getByTestId('approvals-title-text')).toHaveText('Pending Approvals');
  await expect(page.getByTestId('approvals-count-text')).toContainText('awaiting decision');

  const card = page.getByTestId('approval-card').filter({ hasText: vpn.title });
  await expect(card).toHaveCount(1);
  await expect(card.getByTestId('approval-card-reference-text')).toHaveText(vpn.reference);
  await expect(card.getByTestId('approval-card-requester-text')).toContainText('Ravi Requester');
  await expect(card.getByTestId('approval-card-duration-text')).toContainText('3 months (max allowed)');
  await expect(card.getByTestId('approval-card-expiry-text')).toBeVisible();
  await expect(card.getByTestId('approval-card-approver-type-text')).toContainText('Reporting Manager');
  await expect(card.getByTestId('approval-card-justification-text')).toContainText('finance share');

  await card.getByTestId('approval-card-approve-btn').click();
  await expect(page.getByTestId('toast-text').first()).toContainText(`${vpn.reference} approved and assigned to`);
  await expect(card).toHaveCount(0);

  // The requester now sees it in progress, with an Assignee and the approval recorded.
  await page.goto(`/requests/${vpn.id}`);
  await expect(page.getByTestId('request-status-badge')).toContainText('In Progress');
  await expect(page.getByTestId('request-detail-assignee-text')).not.toHaveText('Unassigned');
  await expect(page.getByTestId('request-approval-decision-text')).toContainText('Approved');
  await expect(page.getByTestId('request-approval-decided-by-text')).toContainText('Meera Manager');
});

test('the manager rejects with a reason, and the requester sees a closed request with no Reopen', async ({ page, browser, request }) => {
  const vpn = await raiseVpn(request, users.requester, '10.100.21.1');

  await signInAs(page, users.manager, '10.100.21.2');
  await page.goto('/approvals');
  const card = page.getByTestId('approval-card').filter({ hasText: vpn.title });
  await expect(card).toHaveCount(1);

  await card.getByTestId('approval-card-reject-btn').click();
  await expect(card.getByTestId('approval-card-reject-box')).toBeVisible();
  await card.getByTestId('approval-card-reject-confirm-btn').click();
  await expect(card.getByTestId('approval-card-error-text')).toContainText('Say why');

  await card.getByTestId('approval-card-reject-input').fill('Use the existing audit laptop instead.');
  await card.getByTestId('approval-card-reject-confirm-btn').click();
  await expect(page.getByTestId('toast-text').first()).toContainText(`${vpn.reference} was rejected and closed.`);
  await expect(card).toHaveCount(0);

  const requesterContext = await browser.newContext();
  const ravi = await requesterContext.newPage();
  await signInAs(ravi, users.requester, '10.100.21.3');
  await ravi.goto(`/requests/${vpn.id}`);
  await expect(ravi.getByTestId('request-status-badge')).toContainText('Resolved');
  await expect(ravi.getByTestId('request-approval-decision-text')).toContainText('Rejected');
  await expect(ravi.getByTestId('request-approval-reason-text')).toContainText('Use the existing audit laptop instead.');
  await expect(ravi.getByTestId('request-reopen-btn')).toHaveCount(0);
  await expect(ravi.getByTestId('comment-item').filter({ hasText: 'Use the existing audit laptop instead.' })).toHaveCount(1);
  await requesterContext.close();
});

test('the manager decides from the request page, where the conversation is read-only', async ({ page, request }) => {
  const vpn = await raiseVpn(request, users.requester, '10.100.22.1');

  await signInAs(page, users.manager, '10.100.22.2');
  await page.goto(`/requests/${vpn.id}`);

  await expect(page.getByTestId('request-approve-btn')).toBeVisible();
  await expect(page.getByTestId('request-reject-btn')).toBeVisible();
  await expect(page.getByTestId('comment-readonly-text')).toBeVisible();
  await expect(page.getByTestId('post-comment-btn')).toHaveCount(0);

  await page.getByTestId('request-approve-btn').click();
  await page.getByTestId('workflow-message-input').fill('Fine for the audit.');
  await page.getByTestId('workflow-confirm-btn').click();

  await expect(page.getByTestId('request-status-badge')).toContainText('In Progress');
  await expect(page.getByTestId('request-approval-reason-text')).toContainText('Fine for the audit.');
  await expect(page.getByTestId('request-approve-btn')).toHaveCount(0);
});

test('an approval that has waited too long is flagged', async ({ page, request }) => {
  const vpn = await raiseVpn(request, users.requester, '10.100.25.1');
  expect((await request.post(`${apiUrl}/api/test/requests/${vpn.id}/backdate-approval?days=10`)).status()).toBe(204);

  await signInAs(page, users.manager, '10.100.25.2');
  await page.goto('/approvals');

  const card = page.getByTestId('approval-card').filter({ hasText: vpn.title });
  await expect(card.getByTestId('approval-card-overdue-chip')).toContainText('Waiting too long');
});

test('someone with nothing to approve has no menu link and an empty page', async ({ page }) => {
  await signInAs(page, users.noManager, '10.100.23.1');
  await page.goto('/my-requests');
  await expect(page.getByTestId('nav-pending-approvals-link')).toHaveCount(0);

  await page.goto('/approvals');
  await expect(page.getByTestId('approvals-empty-card')).toBeVisible();
});

test('the Admin decides a request that has no reporting manager', async ({ page, request }) => {
  const vpn = await raiseVpn(request, users.noManager, '10.100.24.1');

  await signInAs(page, users.admin, '10.100.24.2');
  await page.goto('/dashboard');
  await page.getByTestId('nav-pending-approvals-link').click();

  const card = page.getByTestId('approval-card').filter({ hasText: vpn.title });
  await expect(card).toHaveCount(1);
  await expect(card.getByTestId('approval-card-approver-type-text')).toContainText('Admin');
  await card.getByTestId('approval-card-approve-btn').click();
  await expect(page.getByTestId('toast-text').first()).toContainText(`${vpn.reference} approved`);
  await expect(card).toHaveCount(0);
});
