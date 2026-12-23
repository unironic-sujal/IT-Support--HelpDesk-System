import { expect, test } from '@playwright/test';
import { apiUrl, users } from '../support/env';
import { signInAs } from '../support/session';
import { changeStatus, raiseAssigned } from '../support/workflow';

test('the history reads as a timeline in words: holds with their reason and length, approvals with who decided, no codes', async ({
  page,
  request,
}) => {
  test.setTimeout(90_000);
  const s = await raiseAssigned(request, '10.120.1');
  expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' })).status()).toBe(200);
  expect(
    (
      await changeStatus(request, s.assignee, s.id, {
        toStatus: 'BlockedWaitingForApproval',
        holdReason: 'ThirdParty',
        comment: 'Waiting for the courier.',
      })
    ).status(),
  ).toBe(200);
  expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' })).status()).toBe(200);
  expect(
    (
      await changeStatus(request, s.assignee, s.id, {
        toStatus: 'BlockedWaitingForApproval',
        holdReason: 'Approval',
        comment: 'Needs a licence.',
      })
    ).status(),
  ).toBe(200);
  expect((await request.post(`${apiUrl}/api/requests/${s.id}/approve`, { headers: s.admin, data: { reason: 'Go ahead.' } })).status()).toBe(
    200,
  );
  expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'Resolved', comment: 'Done.' })).status()).toBe(200);

  await signInAs(page, users.requester, '10.120.9.1');
  await page.goto(`/requests/${s.id}`);

  const card = page.getByTestId('request-history-card');
  await expect(card).toBeVisible();
  await expect(page.getByTestId('request-history-day-text')).toHaveText('Today');

  // Newest first, each in words.
  const titles = page.getByTestId('request-history-title-text');
  await expect(titles).toHaveText([
    'Resolved',
    'Work resumed',
    'Approved',
    'Approval requested from Asha Admin',
    'Put on hold',
    'Work resumed',
    'Put on hold',
    'Work started',
    'Assigned to ' + s.assigneeName,
    'Request created',
  ]);

  // A hold says why, and a resume says how long it lasted. The approval names who decided and what they wrote.
  await expect(card).toContainText('Waiting for a third party');
  await expect(card).toContainText('Waiting for approval');
  await expect(card).toContainText('After approval');
  await expect(card.getByTestId('request-history-item').filter({ hasText: 'Work resumed' }).first()).toContainText('On hold for');
  const approved = card.getByTestId('request-history-item').filter({ hasText: 'Approved' }).first();
  await expect(approved).toContainText('Go ahead.');
  await expect(approved.getByTestId('request-history-actor-text')).toHaveText('Asha Admin');
  await expect(
    card.getByTestId('request-history-item').filter({ hasText: 'Assigned to' }).getByTestId('request-history-actor-text'),
  ).toHaveText('Automatic');

  // No codes from the database.
  await expect(card).not.toContainText('ThirdParty');
  await expect(card).not.toContainText('BlockedWaitingForApproval');
  await expect(card).not.toContainText('Blocked / Waiting');
});
