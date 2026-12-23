import { expect, test } from '@playwright/test';
import { apiUrl, assigneeCredentials, users } from '../support/env';
import { signInAs } from '../support/session';
import { changeStatus, raiseAssigned, resolveAsAssignee } from '../support/workflow';

test('asking for approval: the form asks why, the note is on the approval card and on the Admin’s Pending Approvals, and the conversation shows a hold card', async ({
  page,
  browser,
  request,
}) => {
  test.setTimeout(90_000);
  const s = await raiseAssigned(request, '10.116.1');
  const title = ((await (await request.get(`${apiUrl}/api/requests/${s.id}`, { headers: s.requester })).json()) as { title: string }).title;
  expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' })).status()).toBe(200);

  await signInAs(page, assigneeCredentials(s.assigneeName), '10.116.9.1');
  await page.goto(`/requests/${s.id}`);
  await page.getByTestId('request-hold-btn').click();
  await expect(page.getByTestId('workflow-panel')).toContainText('Message to the requester');

  // The form asks what the chosen reason needs, and says who reads the answer.
  await page.getByTestId('workflow-hold-reason-select').selectOption('Approval');
  await expect(page.getByTestId('workflow-panel')).toContainText('Why does this need approval?');
  await expect(page.getByTestId('workflow-message-hint-text')).toContainText('The Admin who decides reads this');
  await page.getByTestId('workflow-message-input').fill('Needs a licence for the CAD tool.');
  await page.getByTestId('workflow-confirm-btn').click();

  // The approval card says who asked and what they wrote.
  await expect(page.getByTestId('request-approval-asked-by-text')).toContainText(s.assigneeName);
  await expect(page.getByTestId('request-approval-note-text')).toHaveText('Needs a licence for the CAD tool.');

  // The conversation shows it as a hold, not as one more reply.
  const items = page.getByTestId('comment-item');
  await expect(items).toHaveCount(1);
  await expect(items).toHaveAttribute('data-kind', 'OnHold');
  await expect(page.getByTestId('comment-event-title-text')).toContainText(`${s.assigneeName} put this request on hold`);
  await expect(page.getByTestId('comment-event-reason-chip')).toHaveText('Waiting for an Admin to approve');
  await expect(page.getByTestId('comment-body-text')).toHaveText('Needs a licence for the CAD tool.');
  await expect(page.getByTestId('comment-bubble')).toHaveCount(0);

  // The Admin reads it where they decide.
  const adminContext = await browser.newContext();
  const admin = await adminContext.newPage();
  await signInAs(admin, users.admin, '10.116.9.2');
  await admin.goto('/approvals');
  const pending = admin.getByTestId('approval-card').filter({ hasText: title });
  await expect(pending).toHaveCount(1);
  await expect(pending.getByTestId('approval-card-note-text')).toHaveText('Needs a licence for the CAD tool.');
  await adminContext.close();
});

test('what a person wrote sits on the right and what others wrote on the left, with the day above', async ({ page, request }) => {
  const s = await raiseAssigned(request, '10.116.2');
  const reply = await request.post(`${apiUrl}/api/requests/${s.id}/comments`, {
    headers: s.assignee,
    data: { body: 'Hello from support', isInternal: false },
  });
  expect(reply.status()).toBe(201);

  await signInAs(page, users.requester, '10.116.9.3');
  await page.goto(`/requests/${s.id}`);
  await page.getByTestId('comment-input').fill('Hello from Ravi');
  await page.getByTestId('post-comment-btn').click();

  const items = page.getByTestId('comment-item');
  await expect(items).toHaveCount(2);
  await expect(items.nth(0)).toHaveAttribute('data-mine', 'false');
  await expect(items.nth(1)).toHaveAttribute('data-mine', 'true');
  await expect(page.getByTestId('comment-day-text')).toHaveText('Today');

  const bubbles = page.getByTestId('comment-bubble');
  const theirs = (await bubbles.nth(0).boundingBox())!;
  const mine = (await bubbles.nth(1).boundingBox())!;
  expect(mine.x).toBeGreaterThan(theirs.x);
  expect(mine.x + mine.width - (theirs.x + theirs.width)).toBeGreaterThan(200);
});

test('a resolution is a card that says who resolved the request', async ({ page, request }) => {
  const s = await raiseAssigned(request, '10.116.3');
  await resolveAsAssignee(request, s, 'Updated the dock firmware.');

  await signInAs(page, users.requester, '10.116.9.4');
  await page.goto(`/requests/${s.id}`);

  const items = page.getByTestId('comment-item');
  await expect(items).toHaveCount(1);
  await expect(items).toHaveAttribute('data-kind', 'Resolution');
  await expect(page.getByTestId('comment-event-title-text')).toContainText(`${s.assigneeName} resolved this request`);
  await expect(page.getByTestId('comment-body-text')).toHaveText('Updated the dock firmware.');
});

test('an Admin’s note on approving shows in the conversation at once, and a Requester’s reason for reopening does too', async ({
  page,
  browser,
  request,
}) => {
  test.setTimeout(90_000);
  const held = await raiseAssigned(request, '10.116.4');
  expect((await changeStatus(request, held.assignee, held.id, { toStatus: 'InProgress' })).status()).toBe(200);
  expect(
    (
      await changeStatus(request, held.assignee, held.id, {
        toStatus: 'BlockedWaitingForApproval',
        holdReason: 'Approval',
        comment: 'Needs a licence.',
      })
    ).status(),
  ).toBe(200);

  await signInAs(page, users.admin, '10.116.9.5');
  await page.goto(`/requests/${held.id}`);
  await page.getByTestId('request-approve-btn').click();
  await page.getByTestId('workflow-message-input').fill('Go ahead, the budget is cleared.');
  await page.getByTestId('workflow-confirm-btn').click();

  const approval = page.getByTestId('comment-item').and(page.locator('[data-kind="Approval"]'));
  await expect(approval).toHaveCount(1);
  await expect(approval.getByTestId('comment-event-title-text')).toContainText('Asha Admin approved this request');
  await expect(approval.getByTestId('comment-body-text')).toHaveText('Go ahead, the budget is cleared.');

  // The Requester reopens a resolved request and the reason lands in the conversation without a reload.
  const resolved = await raiseAssigned(request, '10.116.5');
  await resolveAsAssignee(request, resolved, 'Replaced the battery.');
  const requesterContext = await browser.newContext();
  const ravi = await requesterContext.newPage();
  await signInAs(ravi, users.requester, '10.116.9.6');
  await ravi.goto(`/requests/${resolved.id}`);
  await ravi.getByTestId('request-reopen-btn').click();
  await ravi.getByTestId('workflow-message-input').fill('It still will not boot.');
  await ravi.getByTestId('workflow-confirm-btn').click();

  const reopening = ravi.getByTestId('comment-item').and(ravi.locator('[data-kind="Reopening"]'));
  await expect(reopening).toHaveCount(1);
  await expect(reopening.getByTestId('comment-event-title-text')).toContainText('Ravi Requester reopened this request');
  await expect(reopening.getByTestId('comment-body-text')).toHaveText('It still will not boot.');
  await requesterContext.close();
});
