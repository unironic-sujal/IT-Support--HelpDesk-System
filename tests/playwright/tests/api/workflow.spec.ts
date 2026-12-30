import { expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, users } from '../support/env';
import { changeStatus, getRequest, raiseAssigned } from '../support/workflow';

test.describe('the status workflow', () => {
  test('an Assignee works a request New to In Progress, waits for information, resumes and resolves it', async ({ request }) => {
    const s = await raiseAssigned(request, '10.80.1');

    const started = await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' });
    expect(started.status()).toBe(200);
    expect((await started.json()).status).toBe('InProgress');

    const held = await changeStatus(request, s.assignee, s.id, {
      toStatus: 'BlockedWaitingForApproval',
      holdReason: 'Information',
      comment: 'Which laptop model is it?',
    });
    expect(held.status()).toBe(200);
    const heldBody = await held.json();
    expect(heldBody).toMatchObject({ status: 'BlockedWaitingForApproval', holdReason: 'Information' });
    expect(heldBody.sla.state).toBe('Paused');

    const reply = await request.post(`${apiUrl}/api/requests/${s.id}/comments`, {
      headers: s.requester,
      data: { body: 'It is a Dell Latitude 7420.', isInternal: false },
    });
    expect(reply.status()).toBe(201);
    expect((await getRequest(request, s.requester, s.id)).status, 'a reply does not change the status by itself').toBe('BlockedWaitingForApproval');

    const resumed = await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' });
    expect((await resumed.json()).holdReason).toBeNull();

    const resolved = await changeStatus(request, s.assignee, s.id, { toStatus: 'Resolved', comment: 'Replaced the battery.' });
    expect(resolved.status()).toBe(200);
    const done = await resolved.json();
    expect(done.status).toBe('Resolved');
    expect(done.resolvedAt).toBeTruthy();
    expect(['Met', 'Breached']).toContain(done.sla.state);

    const comments = await (await request.get(`${apiUrl}/api/requests/${s.id}/comments`, { headers: s.requester })).json();
    expect(comments.map((item: { body: string }) => item.body)).toEqual([
      'Which laptop model is it?',
      'It is a Dell Latitude 7420.',
      'Replaced the battery.',
    ]);

    const history = await (await request.get(`${apiUrl}/api/requests/${s.id}/history`, { headers: s.requester })).json();
    const changes = history.filter((entry: { eventType: string }) => entry.eventType === 'StatusChanged');
    expect(changes.map((entry: { oldValue: string; newValue: string }) => `${entry.oldValue}>${entry.newValue}`)).toEqual([
      'New>InProgress',
      'InProgress>BlockedWaitingForApproval',
      'BlockedWaitingForApproval>InProgress',
      'InProgress>Resolved',
    ]);
  });

  test('New straight to Resolved is refused with 409, naming both statuses, and nothing is recorded', async ({ request }) => {
    const s = await raiseAssigned(request, '10.80.2');
    const before = await (await request.get(`${apiUrl}/api/requests/${s.id}/history`, { headers: s.assignee })).json();

    const response = await changeStatus(request, s.assignee, s.id, { toStatus: 'Resolved', comment: 'Done already.' });

    expect(response.status()).toBe(409);
    expect((await response.json()).detail).toBe('A request that is New cannot be changed to Resolved.');
    expect((await getRequest(request, s.assignee, s.id)).status).toBe('New');
    const after = await (await request.get(`${apiUrl}/api/requests/${s.id}/history`, { headers: s.assignee })).json();
    expect(after).toHaveLength(before.length);
    const comments = await (await request.get(`${apiUrl}/api/requests/${s.id}/comments`, { headers: s.assignee })).json();
    expect(comments).toHaveLength(0);
  });

  test('an Admin gets 409 for an invalid change too, and can start the request', async ({ request }) => {
    const s = await raiseAssigned(request, '10.80.3');

    const invalid = await changeStatus(request, s.admin, s.id, { toStatus: 'Resolved', comment: 'Done.' });
    expect(invalid.status()).toBe(409);

    const valid = await changeStatus(request, s.admin, s.id, { toStatus: 'InProgress' });
    expect(valid.status()).toBe(200);
  });

  test('a change made on a stale copy of the request is refused with 409', async ({ request }) => {
    const s = await raiseAssigned(request, '10.80.4');
    const stale = await getRequest(request, s.assignee, s.id);

    const first = await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress', rowVersion: stale.rowVersion });
    expect(first.status()).toBe(200);

    const second = await request.post(`${apiUrl}/api/requests/${s.id}/priority`, {
      headers: s.admin,
      data: { priority: 'High', reason: 'Escalated by phone.', rowVersion: stale.rowVersion },
    });
    expect(second.status()).toBe(409);
    expect((await second.json()).detail).toContain('changed by someone else');
    expect((await getRequest(request, s.admin, s.id)).priority).toBe('Medium');
  });

  test('mandatory reasons are enforced with field errors', async ({ request }) => {
    const s = await raiseAssigned(request, '10.80.5');
    await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' });

    const noReason = await changeStatus(request, s.assignee, s.id, { toStatus: 'BlockedWaitingForApproval' });
    expect(noReason.status()).toBe(400);
    expect((await noReason.json()).errors.holdReason).toBeTruthy();

    const noQuestion = await changeStatus(request, s.assignee, s.id, { toStatus: 'BlockedWaitingForApproval', holdReason: 'Information' });
    expect((await noQuestion.json()).errors.comment).toBeTruthy();

    const noResolution = await changeStatus(request, s.assignee, s.id, { toStatus: 'Resolved' });
    expect(noResolution.status()).toBe(400);
    expect((await noResolution.json()).errors.comment).toBeTruthy();

    const unknown = await changeStatus(request, s.assignee, s.id, { toStatus: 'Closed' });
    expect(unknown.status()).toBe(400);

    expect((await getRequest(request, s.assignee, s.id)).status).toBe('InProgress');
  });

  test('who may change a status: Requester 403, other Requester 404, other Assignee 404', async ({ request }) => {
    const s = await raiseAssigned(request, '10.80.6');
    const otherRequester = bearer(await loginAs(request, users.otherRequester, '10.80.6.4'));
    const otherAssignee = bearer(await loginAs(request, { ...users.assignee, email: s.assigneeName.startsWith('Sam') ? 'omar.assignee@helpdesk.local' : 'sam.assignee@helpdesk.local' }, '10.80.6.5'));

    expect((await changeStatus(request, s.requester, s.id, { toStatus: 'InProgress' })).status()).toBe(403);
    expect((await changeStatus(request, otherRequester, s.id, { toStatus: 'InProgress' })).status()).toBe(404);
    expect((await changeStatus(request, otherAssignee, s.id, { toStatus: 'InProgress' })).status()).toBe(404);
    expect((await getRequest(request, s.assignee, s.id)).status).toBe('New');
  });

  test('the detail offers only the actions the viewer may take', async ({ request }) => {
    const s = await raiseAssigned(request, '10.80.7');

    expect((await getRequest(request, s.assignee, s.id)).actions).toEqual(['Start', 'ChangePriority', 'AddInternalNote', 'Comment', 'Attach', 'AskReassign']);
    expect((await getRequest(request, s.requester, s.id)).actions).toEqual(['Comment', 'Attach']);

    await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' });
    expect((await getRequest(request, s.assignee, s.id)).actions).toEqual(['Hold', 'Resolve', 'ChangePriority', 'AddInternalNote', 'Comment', 'Attach', 'AskReassign']);

    await changeStatus(request, s.assignee, s.id, { toStatus: 'Resolved', comment: 'Done.' });
    expect((await getRequest(request, s.requester, s.id)).actions).toEqual(['Reopen', 'Rate', 'Comment']);
    expect((await getRequest(request, s.assignee, s.id)).actions).toEqual(['AddInternalNote', 'Comment']);
  });
});

test.describe('reopening', () => {
  test('the Requester reopens a resolved request with a reason and the Assignee keeps it', async ({ request }) => {
    const s = await raiseAssigned(request, '10.80.8');
    await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' });
    await changeStatus(request, s.assignee, s.id, { toStatus: 'Resolved', comment: 'Done.' });

    const reopened = await request.post(`${apiUrl}/api/requests/${s.id}/reopen`, { headers: s.requester, data: { reason: 'It broke again.' } });

    expect(reopened.status()).toBe(200);
    const body = await reopened.json();
    expect(body).toMatchObject({ status: 'InProgress', resolvedAt: null, reopenCount: 1, assigneeName: s.assigneeName });
    const history = await (await request.get(`${apiUrl}/api/requests/${s.id}/history`, { headers: s.requester })).json();
    expect(history.at(-1)).toMatchObject({ eventType: 'Reopened', reason: 'It broke again.' });
  });

  test('reopen needs a reason, a resolved request and the right person', async ({ request }) => {
    const s = await raiseAssigned(request, '10.80.9');
    const reopen = (headers: Record<string, string>, data: object) => request.post(`${apiUrl}/api/requests/${s.id}/reopen`, { headers, data });

    expect((await reopen(s.requester, { reason: 'Not resolved yet.' })).status()).toBe(409);

    await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' });
    await changeStatus(request, s.assignee, s.id, { toStatus: 'Resolved', comment: 'Done.' });

    expect((await reopen(s.requester, { reason: ' ' })).status()).toBe(400);
    expect((await reopen(s.assignee, { reason: 'Let me.' })).status()).toBe(403);
    const otherRequester = bearer(await loginAs(request, users.otherRequester, '10.80.9.4'));
    expect((await reopen(otherRequester, { reason: 'Not mine.' })).status()).toBe(404);
    expect((await reopen(s.admin, { reason: 'Admin reopen.' })).status()).toBe(200);
  });
});

test.describe('priority', () => {
  test('an Assignee changes priority with a reason; the history and the SLA target follow', async ({ request }) => {
    const s = await raiseAssigned(request, '10.80.10');

    const response = await request.post(`${apiUrl}/api/requests/${s.id}/priority`, {
      headers: s.assignee,
      data: { priority: 'Critical', reason: 'The whole team is blocked.' },
    });

    expect(response.status()).toBe(200);
    const body = await response.json();
    expect(body).toMatchObject({ priority: 'Critical', slaTargetMinutes: 240 });
    expect(body.sla.targetMinutes).toBe(240);

    const history = await (await request.get(`${apiUrl}/api/requests/${s.id}/history`, { headers: s.assignee })).json();
    expect(history.at(-1)).toMatchObject({
      eventType: 'PriorityChanged',
      oldValue: 'Medium',
      newValue: 'Critical',
      reason: 'The whole team is blocked.',
      actorName: s.assigneeName,
    });
  });

  test('a reason is required, the priority must change, and a Requester gets 403', async ({ request }) => {
    const s = await raiseAssigned(request, '10.80.11');
    const change = (headers: Record<string, string>, data: object) => request.post(`${apiUrl}/api/requests/${s.id}/priority`, { headers, data });

    const noReason = await change(s.assignee, { priority: 'High', reason: '' });
    expect(noReason.status()).toBe(400);
    expect((await noReason.json()).errors.reason).toBeTruthy();

    const same = await change(s.assignee, { priority: 'Medium', reason: 'No change.' });
    expect(same.status()).toBe(400);
    expect((await same.json()).errors.priority).toBeTruthy();

    expect((await change(s.requester, { priority: 'High', reason: 'Please.' })).status()).toBe(403);
  });

  test('an outage can never go below High but can go to Critical', async ({ request }) => {
    const s = await raiseAssigned(request, '10.80.12', 'outage');
    const change = (priority: string) =>
      request.post(`${apiUrl}/api/requests/${s.id}/priority`, { headers: s.assignee, data: { priority, reason: 'Reassessed.' } });

    const lower = await change('Medium');
    expect(lower.status()).toBe(400);
    expect((await lower.json()).errors.priority[0]).toContain('cannot be set below High');

    expect((await change('Critical')).status()).toBe(200);
  });
});

test.describe('comments', () => {
  test('internal notes are never returned to the Requester and a Requester cannot write one', async ({ request }) => {
    const s = await raiseAssigned(request, '10.80.13');
    const post = (headers: Record<string, string>, body: string, isInternal: boolean) =>
      request.post(`${apiUrl}/api/requests/${s.id}/comments`, { headers, data: { body, isInternal } });

    expect((await post(s.assignee, 'Root cause: bad cable.', true)).status()).toBe(201);
    expect((await post(s.assignee, 'Looking into it.', false)).status()).toBe(201);
    expect((await post(s.requester, 'Secret.', true)).status()).toBe(403);

    const forRequester = await (await request.get(`${apiUrl}/api/requests/${s.id}/comments`, { headers: s.requester })).json();
    const forAssignee = await (await request.get(`${apiUrl}/api/requests/${s.id}/comments`, { headers: s.assignee })).json();

    expect(forRequester.map((item: { body: string }) => item.body)).toEqual(['Looking into it.']);
    expect(forAssignee.map((item: { body: string }) => item.body)).toEqual(['Root cause: bad cable.', 'Looking into it.']);
    expect(forAssignee[0]).toMatchObject({ isInternal: true, authorName: s.assigneeName, authorRole: 'Assignee' });
  });

  test('a comment is plain text of 1 to 2,000 characters and a stranger gets 404', async ({ request }) => {
    const s = await raiseAssigned(request, '10.80.14');
    const post = (headers: Record<string, string>, body: string) =>
      request.post(`${apiUrl}/api/requests/${s.id}/comments`, { headers, data: { body, isInternal: false } });
    const stranger = bearer(await loginAs(request, users.otherRequester, '10.80.14.4'));

    const markup = await post(s.requester, '<img src=x onerror=alert(1)>');
    expect(markup.status()).toBe(201);
    expect((await markup.json()).body).toBe('<img src=x onerror=alert(1)>');

    expect((await post(s.requester, '   ')).status()).toBe(400);
    expect((await post(s.requester, 'a'.repeat(2001))).status()).toBe(400);
    expect((await post(stranger, 'Hello')).status()).toBe(404);
  });
});

test.describe('automatic assignment and the SLA clock', () => {
  test('a new request is assigned to an available Assignee linked to its sub-category, by the System', async ({ request }) => {
    const s = await raiseAssigned(request, '10.80.15');

    expect(['Sam Assignee', 'Omar Assignee']).toContain(s.assigneeName);
    const history = await (await request.get(`${apiUrl}/api/requests/${s.id}/history`, { headers: s.admin })).json();
    expect(history.find((entry: { eventType: string }) => entry.eventType === 'Assigned')).toMatchObject({
      newValue: s.assigneeName,
      actorName: 'System',
    });
    expect((await getRequest(request, s.admin, s.id)).status).toBe('New');
  });

  test('work is shared out: requests alternate between the two linked Assignees and skip an unavailable one', async ({ request }) => {
    const requester = bearer(await loginAs(request, users.requester, '10.80.16.1'));
    const names: string[] = [];

    for (let count = 0; count < 4; count++) {
      const response = await request.post(`${apiUrl}/api/requests`, {
        headers: requester,
        data: { title: `Printer check ${count}`, description: 'The printer jams on every page.', subCategoryId: 9, assetTag: 'PR-0001', deviceType: 'Printer' },
      });
      names.push((await response.json()).assigneeName);
    }

    expect(names.every((name) => ['Sam Assignee', 'Omar Assignee'].includes(name))).toBe(true);
    expect(new Set(names).size).toBe(2);
  });

  test('the SLA starts On track with a due time, pauses while blocked and shows the target', async ({ request }) => {
    const s = await raiseAssigned(request, '10.80.17');

    const fresh = await getRequest(request, s.assignee, s.id);
    expect(fresh.sla).toMatchObject({ state: 'OnTrack', targetMinutes: 1440 });
    expect(fresh.sla.dueAt).toBeTruthy();

    await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' });
    const blocked = await changeStatus(request, s.assignee, s.id, { toStatus: 'BlockedWaitingForApproval', holdReason: 'ThirdParty' });
    const body = await blocked.json();
    expect(body.sla.state).toBe('Paused');
    expect(body.sla.dueAt).toBeNull();
  });
});
