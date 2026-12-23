import { APIRequestContext, expect, test } from '@playwright/test';
import { apiUrl } from '../support/env';
import { Scenario, changeStatus, raiseAssigned } from '../support/workflow';

interface CommentView {
  authorName: string;
  authorRole: string;
  body: string;
  isInternal: boolean;
  kind: string;
  holdReason: string | null;
}

interface ApprovalView {
  kind: string;
  requestedByName: string | null;
  requestNote: string | null;
}

interface PendingView {
  requestId: number;
  kind: string;
  requestedByAssigneeName: string | null;
  requestNote: string | null;
}

async function start(request: APIRequestContext, s: Scenario): Promise<void> {
  const started = await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' });
  expect(started.status(), await started.text()).toBe(200);
}

async function comments(request: APIRequestContext, headers: Record<string, string>, id: number): Promise<CommentView[]> {
  const response = await request.get(`${apiUrl}/api/requests/${id}/comments`, { headers });
  expect(response.status()).toBe(200);
  return (await response.json()) as CommentView[];
}

const kinds = (list: CommentView[]) => list.map(({ kind, holdReason, body }) => ({ kind, holdReason, body }));

test.describe('the conversation says where a message came from', () => {
  test('the message that goes with a hold is a hold message that says why, and a reply after it is a plain reply', async ({ request }) => {
    const s = await raiseAssigned(request, '10.114.1');
    await start(request, s);

    const hold = await changeStatus(request, s.assignee, s.id, {
      toStatus: 'BlockedWaitingForApproval',
      holdReason: 'Information',
      comment: 'Which dock model is it?',
    });
    expect(hold.status(), await hold.text()).toBe(200);
    const reply = await request.post(`${apiUrl}/api/requests/${s.id}/comments`, {
      headers: s.requester,
      data: { body: 'The Dell WD19.', isInternal: false },
    });
    expect(reply.status()).toBe(201);

    expect(kinds(await comments(request, s.requester, s.id))).toEqual([
      { kind: 'OnHold', holdReason: 'Information', body: 'Which dock model is it?' },
      { kind: 'Reply', holdReason: null, body: 'The Dell WD19.' },
    ]);
  });

  test('each hold reason is kept with its message, and a hold with no words leaves nothing in the conversation', async ({ request }) => {
    const s = await raiseAssigned(request, '10.114.2');
    await start(request, s);

    expect(
      (await changeStatus(request, s.assignee, s.id, { toStatus: 'BlockedWaitingForApproval', holdReason: 'ThirdParty' })).status(),
    ).toBe(200);
    expect(await comments(request, s.requester, s.id)).toEqual([]);

    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress', comment: 'The vendor is back.' })).status()).toBe(200);
    expect(
      (
        await changeStatus(request, s.assignee, s.id, {
          toStatus: 'BlockedWaitingForApproval',
          holdReason: 'ThirdParty',
          comment: 'Waiting for the courier.',
        })
      ).status(),
    ).toBe(200);

    expect(kinds(await comments(request, s.requester, s.id))).toEqual([
      { kind: 'Reply', holdReason: null, body: 'The vendor is back.' },
      { kind: 'OnHold', holdReason: 'ThirdParty', body: 'Waiting for the courier.' },
    ]);
  });

  test('resolving makes a resolution message, and an internal note stays a reply that only staff can read', async ({ request }) => {
    const s = await raiseAssigned(request, '10.114.3');
    await start(request, s);
    const note = await request.post(`${apiUrl}/api/requests/${s.id}/comments`, {
      headers: s.assignee,
      data: { body: 'Probably the dock firmware.', isInternal: true },
    });
    expect(note.status()).toBe(201);

    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'Resolved', comment: 'Updated the dock firmware.' })).status()).toBe(
      200,
    );

    expect(kinds(await comments(request, s.assignee, s.id))).toEqual([
      { kind: 'Reply', holdReason: null, body: 'Probably the dock firmware.' },
      { kind: 'Resolution', holdReason: null, body: 'Updated the dock firmware.' },
    ]);
    expect(kinds(await comments(request, s.requester, s.id))).toEqual([
      { kind: 'Resolution', holdReason: null, body: 'Updated the dock firmware.' },
    ]);
  });

  test('a hold for approval keeps what the Assignee wrote on the approval, shows it to the Admin who decides, and a rejection is marked as one', async ({
    request,
  }) => {
    const s = await raiseAssigned(request, '10.114.4');
    await start(request, s);

    const hold = await changeStatus(request, s.assignee, s.id, {
      toStatus: 'BlockedWaitingForApproval',
      holdReason: 'Approval',
      comment: 'Needs a licence for the CAD tool.',
    });
    expect(hold.status(), await hold.text()).toBe(200);

    // The requester reads it on the approval card too, and so does whoever decides.
    for (const headers of [s.requester, s.admin]) {
      const detail = (await (await request.get(`${apiUrl}/api/requests/${s.id}`, { headers })).json()) as { approval: ApprovalView };
      expect(detail.approval).toMatchObject({
        kind: 'AssigneeHold',
        requestedByName: s.assigneeName,
        requestNote: 'Needs a licence for the CAD tool.',
      });
    }

    const pending = (await (await request.get(`${apiUrl}/api/approvals/pending`, { headers: s.admin })).json()) as PendingView[];
    expect(pending.find((item) => item.requestId === s.id)).toMatchObject({
      kind: 'AssigneeHold',
      requestedByAssigneeName: s.assigneeName,
      requestNote: 'Needs a licence for the CAD tool.',
    });

    const rejected = await request.post(`${apiUrl}/api/requests/${s.id}/reject`, {
      headers: s.admin,
      data: { reason: 'No budget for it this quarter.' },
    });
    expect(rejected.status(), await rejected.text()).toBe(200);

    expect(kinds(await comments(request, s.requester, s.id))).toEqual([
      { kind: 'OnHold', holdReason: 'Approval', body: 'Needs a licence for the CAD tool.' },
      { kind: 'Rejection', holdReason: null, body: 'No budget for it this quarter.' },
    ]);
  });

  test('a hold for approval with no words still says who asked, and has no note', async ({ request }) => {
    const s = await raiseAssigned(request, '10.114.5');
    await start(request, s);

    expect(
      (await changeStatus(request, s.assignee, s.id, { toStatus: 'BlockedWaitingForApproval', holdReason: 'Approval' })).status(),
    ).toBe(200);

    const detail = (await (await request.get(`${apiUrl}/api/requests/${s.id}`, { headers: s.admin })).json()) as { approval: ApprovalView };
    expect(detail.approval).toMatchObject({ kind: 'AssigneeHold', requestedByName: s.assigneeName, requestNote: null });
    expect(await comments(request, s.requester, s.id)).toEqual([]);
  });

  test('approving with a note puts the note in the conversation as an approval, and approving without one adds nothing', async ({
    request,
  }) => {
    const withNote = await raiseAssigned(request, '10.114.6');
    await start(request, withNote);
    expect(
      (
        await changeStatus(request, withNote.assignee, withNote.id, { toStatus: 'BlockedWaitingForApproval', holdReason: 'Approval' })
      ).status(),
    ).toBe(200);
    const approved = await request.post(`${apiUrl}/api/requests/${withNote.id}/approve`, {
      headers: withNote.admin,
      data: { reason: 'Go ahead, the budget is cleared.' },
    });
    expect(approved.status(), await approved.text()).toBe(200);

    for (const headers of [withNote.requester, withNote.assignee]) {
      expect(kinds(await comments(request, headers, withNote.id))).toEqual([
        { kind: 'Approval', holdReason: null, body: 'Go ahead, the budget is cleared.' },
      ]);
    }

    const silent = await raiseAssigned(request, '10.114.7');
    await start(request, silent);
    expect(
      (await changeStatus(request, silent.assignee, silent.id, { toStatus: 'BlockedWaitingForApproval', holdReason: 'Approval' })).status(),
    ).toBe(200);
    expect((await request.post(`${apiUrl}/api/requests/${silent.id}/approve`, { headers: silent.admin, data: {} })).status()).toBe(200);
    expect(await comments(request, silent.requester, silent.id)).toEqual([]);
  });

  test('reopening puts the reason in the conversation, where the Assignee reads it after the resolution', async ({ request }) => {
    const s = await raiseAssigned(request, '10.114.8');
    await start(request, s);
    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'Resolved', comment: 'Replaced the battery.' })).status()).toBe(200);

    const reopened = await request.post(`${apiUrl}/api/requests/${s.id}/reopen`, {
      headers: s.requester,
      data: { reason: 'It still will not boot.' },
    });
    expect(reopened.status(), await reopened.text()).toBe(200);

    const list = await comments(request, s.assignee, s.id);
    expect(kinds(list)).toEqual([
      { kind: 'Resolution', holdReason: null, body: 'Replaced the battery.' },
      { kind: 'Reopening', holdReason: null, body: 'It still will not boot.' },
    ]);
    expect(list[1].authorName).toBe('Ravi Requester');
    expect(list[1].isInternal).toBe(false);
  });
});
