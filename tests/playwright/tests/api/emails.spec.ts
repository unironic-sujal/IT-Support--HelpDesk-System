import { expect, test } from '@playwright/test';
import { apiUrl, assigneeCredentials, users } from '../support/env';
import { bodyOf, mailsTo, waitForMail } from '../support/mail';
import { changeStatus, getRequest, raiseAssigned } from '../support/workflow';

const requesterMail = users.requester.email;

test.describe('notification emails', () => {
  test('a new request sends a confirmation to the requester and assignment emails to both', async ({ request }) => {
    const s = await raiseAssigned(request, '10.92.1');
    const detail = await getRequest(request, s.requester, s.id);
    const assigneeMail = assigneeCredentials(s.assigneeName).email;

    const [confirmation] = await waitForMail(request, requesterMail, detail.reference, 2);
    const forAssignee = await waitForMail(request, assigneeMail, detail.reference);

    const subjects = (await mailsTo(request, requesterMail, detail.reference)).map((mail) => mail.subject);
    expect(subjects).toContain(`[${detail.reference}] We received your request`);
    expect(subjects).toContain(`[${detail.reference}] Your request was assigned`);
    expect(forAssignee.map((mail) => mail.subject)).toEqual([`[${detail.reference}] A request was assigned to you`]);

    const body = await bodyOf(request, confirmation);
    expect(body).toContain(detail.reference);
    expect(body).toContain(`/requests/${s.id}`);
    expect(body).toContain('New');
  });

  test('status changes, a hold question, the resolution and a reopen reach the right people without internal notes', async ({
    request,
  }) => {
    const s = await raiseAssigned(request, '10.92.2');
    const detail = await getRequest(request, s.requester, s.id);
    const assigneeMail = assigneeCredentials(s.assigneeName).email;
    await waitForMail(request, requesterMail, detail.reference, 2);

    const note = await request.post(`${apiUrl}/api/requests/${s.id}/comments`, {
      headers: s.assignee,
      data: { body: 'INTERNAL-ONLY the admin password is hunter2', isInternal: true },
    });
    expect(note.status()).toBe(201);

    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' })).status()).toBe(200);
    const held = await changeStatus(request, s.assignee, s.id, {
      toStatus: 'BlockedWaitingForApproval',
      holdReason: 'Information',
      comment: 'Which dock model is it?',
    });
    expect(held.status()).toBe(200);
    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' })).status()).toBe(200);
    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'Resolved', comment: 'Updated the dock firmware.' })).status()).toBe(200);

    // The requester: confirmation + assigned, then two status emails (start, resume), the "support needs your reply" email for the hold,
    // and one resolved email.
    const toRequester = await waitForMail(request, requesterMail, detail.reference, 6);
    const requesterSubjects = toRequester.map((mail) => mail.subject);
    expect(requesterSubjects).toContain(`[${detail.reference}] Status changed to In Progress`);
    expect(requesterSubjects).toContain(`[${detail.reference}] Support needs your reply`);
    expect(requesterSubjects).not.toContain(`[${detail.reference}] Status changed to Blocked / Waiting (Information)`);
    expect(requesterSubjects).toContain(`[${detail.reference}] Your request was resolved`);

    const hold = toRequester.find((mail) => mail.subject.includes('Support needs your reply'))!;
    expect(await bodyOf(request, hold)).toContain('Which dock model is it?');

    const resolved = toRequester.find((mail) => mail.subject.includes('was resolved'))!;
    expect(await bodyOf(request, resolved)).toContain('Updated the dock firmware.');

    // The assignee gets a status email for each change, including the resolution.
    const toAssignee = await waitForMail(request, assigneeMail, detail.reference, 5);
    expect(toAssignee.map((mail) => mail.subject)).toContain(`[${detail.reference}] Status changed to Resolved`);

    // The requester reopens: both are told, with the reason.
    const reopen = await request.post(`${apiUrl}/api/requests/${s.id}/reopen`, {
      headers: s.requester,
      data: { reason: 'The dock still drops the monitor.' },
    });
    expect(reopen.status()).toBe(200);
    const reopened = (await waitForMail(request, requesterMail, detail.reference, 7)).find((mail) => mail.subject.includes('reopened'))!;
    expect(await bodyOf(request, reopened)).toContain('The dock still drops the monitor.');
    expect((await waitForMail(request, assigneeMail, detail.reference, 6)).some((mail) => mail.subject.includes('reopened'))).toBe(true);

    // No email ever carries the internal note.
    for (const mail of [...(await mailsTo(request, requesterMail, detail.reference)), ...(await mailsTo(request, assigneeMail, detail.reference))]) {
      expect(await bodyOf(request, mail)).not.toContain('hunter2');
    }
  });

  test('a refused change sends no email', async ({ request }) => {
    const s = await raiseAssigned(request, '10.92.3');
    const detail = await getRequest(request, s.requester, s.id);
    await waitForMail(request, requesterMail, detail.reference, 2);

    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'Resolved', comment: 'Done.' })).status()).toBe(409);
    await new Promise((resolve) => setTimeout(resolve, 1500));

    expect((await mailsTo(request, requesterMail, detail.reference)).map((mail) => mail.subject).some((subject) => subject.includes('resolved'))).toBe(false);
  });
});
