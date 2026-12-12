import { APIRequestContext, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { SubCategory } from '../support/data';
import { apiUrl, assigneeCredentials, users } from '../support/env';
import { bodyOf, mailsTo, waitForMail } from '../support/mail';
import { RequestView, changeStatus, getRequest, raiseAssigned } from '../support/workflow';

interface PendingView {
  approvalId: number;
  requestId: number;
  reference: string;
  kind: string;
  approverType: string;
  requesterName: string;
  vpnDurationMonths: number | null;
}

interface VpnView extends RequestView {
  vpnExpiryDate: string | null;
  vpnStartDate: string | null;
  approval: { decision: string; decidedByName: string | null; decisionReason: string | null } | null;
}

function isoDate(daysFromToday: number): string {
  const date = new Date();
  date.setUTCDate(date.getUTCDate() + daysFromToday);
  return date.toISOString().slice(0, 10);
}

async function raiseVpn(request: APIRequestContext, headers: Record<string, string>, months = 3): Promise<VpnView> {
  const response = await request.post(`${apiUrl}/api/requests`, {
    headers,
    data: {
      title: `VPN for a client project ${Date.now()}`,
      description: 'I need to work from the client site next quarter.',
      subCategoryId: SubCategory.Vpn,
      vpnStartDate: isoDate(7),
      vpnDurationMonths: months,
      vpnReason: 'Client project that needs the internal systems.',
    },
  });
  expect(response.status()).toBe(201);
  return (await response.json()) as VpnView;
}

/** Start date plus whole months (the day is clamped to the month's length, as the API does), minus one day. */
function lastDayOfAccess(start: string, months: number): string {
  const [year, month, day] = start.split('-').map(Number);
  const target = new Date(Date.UTC(year, month - 1 + months, 1));
  const daysInMonth = new Date(Date.UTC(target.getUTCFullYear(), target.getUTCMonth() + 1, 0)).getUTCDate();
  target.setUTCDate(Math.min(day, daysInMonth) - 1);
  return target.toISOString().slice(0, 10);
}

const approve = (request: APIRequestContext, headers: Record<string, string>, id: number, data: object = {}) =>
  request.post(`${apiUrl}/api/requests/${id}/approve`, { headers, data });
const reject = (request: APIRequestContext, headers: Record<string, string>, id: number, data: object) =>
  request.post(`${apiUrl}/api/requests/${id}/reject`, { headers, data });

test.describe('approving and rejecting', () => {
  test('the manager approves: the request is assigned, the clock runs, and the requester is told with the reason', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.100.1.1'));
    const meera = bearer(await loginAs(request, users.manager, '10.100.1.2'));
    const created = await raiseVpn(request, ravi);

    expect((await getRequest(request, meera, created.id)).actions).toEqual(expect.arrayContaining(['Approve', 'Reject']));

    const response = await approve(request, meera, created.id, { reason: 'Fine for the project.' });
    expect(response.status()).toBe(200);
    const approved = (await response.json()) as VpnView;

    expect(approved.status).toBe('InProgress');
    expect(approved.assigneeName).toBeTruthy();
    expect(approved.sla.state).not.toBe('Paused');
    expect(approved.approval).toMatchObject({ decision: 'Approved', decidedByName: 'Meera Manager', decisionReason: 'Fine for the project.' });
    expect(approved.actions).not.toContain('Approve');

    const history = await request.get(`${apiUrl}/api/requests/${created.id}/history`, { headers: ravi });
    const events = ((await history.json()) as { eventType: string }[]).map((item) => item.eventType);
    expect(events).toEqual(expect.arrayContaining(['ApprovalRequested', 'Approved', 'Assigned']));

    const mail = (await waitForMail(request, users.requester.email, created.reference, 2)).find((item) => item.subject.includes('was approved'));
    expect(mail, 'the requester gets the approved email').toBeTruthy();
    expect(await bodyOf(request, mail!)).toContain('Fine for the project.');
    await waitForMail(request, `${approved.assigneeName!.split(' ')[0].toLowerCase()}.assignee@helpdesk.local`, created.reference);
  });

  test('the manager rejects: the request is closed, the reason is a public comment, and it cannot be reopened', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.100.2.1'));
    const meera = bearer(await loginAs(request, users.manager, '10.100.2.2'));
    const created = await raiseVpn(request, ravi);

    const response = await reject(request, meera, created.id, { reason: 'Not needed for this project.' });
    expect(response.status()).toBe(200);
    const rejected = (await response.json()) as VpnView;

    expect(rejected.status).toBe('Resolved');
    expect(rejected.sla.state).not.toBe('Running');
    expect(rejected.approval).toMatchObject({ decision: 'Rejected', decisionReason: 'Not needed for this project.' });
    expect(rejected.actions).not.toContain('Reopen');

    const comments = await request.get(`${apiUrl}/api/requests/${created.id}/comments`, { headers: ravi });
    const bodies = ((await comments.json()) as { body: string; isInternal: boolean }[]).filter((item) => !item.isInternal).map((item) => item.body);
    expect(bodies.some((body) => body.includes('Not needed for this project.'))).toBe(true);

    const reopen = await request.post(`${apiUrl}/api/requests/${created.id}/reopen`, { headers: ravi, data: { reason: 'Please look again.' } });
    expect(reopen.status()).toBe(409);

    const mail = (await waitForMail(request, users.requester.email, created.reference, 2)).find((item) => item.subject.includes('was rejected'));
    expect(mail, 'the requester gets the rejected email').toBeTruthy();
    expect(await bodyOf(request, mail!)).toContain('Not needed for this project.');
  });

  test('a rejection needs a reason', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.100.3.1'));
    const meera = bearer(await loginAs(request, users.manager, '10.100.3.2'));
    const created = await raiseVpn(request, ravi);

    const response = await reject(request, meera, created.id, { reason: '' });
    expect(response.status()).toBe(400);
    expect(((await response.json()) as { errors: Record<string, string[]> }).errors['reason']).toBeTruthy();
    expect((await getRequest(request, ravi, created.id)).status).toBe('BlockedWaitingForApproval');
  });

  test('the requester cannot decide their own request, a stranger cannot even see it, and a second decision conflicts', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.100.4.1'));
    const meera = bearer(await loginAs(request, users.manager, '10.100.4.2'));
    const priya = bearer(await loginAs(request, users.otherRequester, '10.100.4.3'));
    const created = await raiseVpn(request, ravi);

    expect((await approve(request, ravi, created.id)).status()).toBe(403);
    expect((await reject(request, ravi, created.id, { reason: 'No.' })).status()).toBe(403);
    expect((await approve(request, priya, created.id)).status()).toBe(404);
    expect((await reject(request, priya, created.id, { reason: 'No.' })).status()).toBe(404);

    expect((await approve(request, meera, created.id)).status()).toBe(200);
    expect((await approve(request, meera, created.id)).status()).toBe(409);
    expect((await reject(request, meera, created.id, { reason: 'Too late.' })).status()).toBe(409);
  });

  test('a stale row version is a conflict and nothing changes', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.100.5.1'));
    const meera = bearer(await loginAs(request, users.manager, '10.100.5.2'));
    const created = await raiseVpn(request, ravi);

    const response = await approve(request, meera, created.id, { rowVersion: 'AAAAAAAAAAA=' });
    expect(response.status()).toBe(409);
    expect((await getRequest(request, meera, created.id)).status).toBe('BlockedWaitingForApproval');
  });

  test('a requester with no manager goes to the Admin, who can decide it', async ({ request }) => {
    const tara = bearer(await loginAs(request, users.noManager, '10.100.6.1'));
    const admin = bearer(await loginAs(request, users.admin, '10.100.6.2'));
    const meera = bearer(await loginAs(request, users.manager, '10.100.6.3'));
    const created = await raiseVpn(request, tara);

    // Meera is nobody's approver for this one.
    expect((await approve(request, meera, created.id)).status()).toBe(404);

    const pending = (await (await request.get(`${apiUrl}/api/approvals/pending`, { headers: admin })).json()) as PendingView[];
    expect(pending.find((item) => item.requestId === created.id)).toMatchObject({ approverType: 'AdminFallback', kind: 'SubCategoryApproval' });

    expect((await approve(request, admin, created.id, {})).status()).toBe(200);
  });
});

test.describe('the pending list and the menu summary', () => {
  test('the manager sees only their own approvals, oldest first, and the count falls after a decision', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.100.7.1'));
    const meera = bearer(await loginAs(request, users.manager, '10.100.7.2'));
    const tara = bearer(await loginAs(request, users.noManager, '10.100.7.3'));

    const first = await raiseVpn(request, ravi, 1);
    const second = await raiseVpn(request, ravi, 2);
    const strangers = await raiseVpn(request, tara);

    const pending = (await (await request.get(`${apiUrl}/api/approvals/pending`, { headers: meera })).json()) as PendingView[];
    const ids = pending.map((item) => item.requestId);
    expect(ids.indexOf(first.id)).toBeGreaterThanOrEqual(0);
    expect(ids.indexOf(first.id)).toBeLessThan(ids.indexOf(second.id));
    expect(ids).not.toContain(strangers.id);
    expect(pending.find((item) => item.requestId === second.id)?.vpnDurationMonths).toBe(2);

    const before = (await (await request.get(`${apiUrl}/api/approvals/summary`, { headers: meera })).json()) as { canApprove: boolean; pendingCount: number };
    expect(before.canApprove).toBe(true);
    expect(before.pendingCount).toBe(pending.length);

    expect((await approve(request, meera, first.id)).status()).toBe(200);
    const after = (await (await request.get(`${apiUrl}/api/approvals/summary`, { headers: meera })).json()) as { pendingCount: number };
    expect(after.pendingCount).toBe(before.pendingCount - 1);
  });

  test('an ordinary requester has nothing to approve, and an Assignee cannot use the approvals endpoints', async ({ request }) => {
    const priya = bearer(await loginAs(request, users.otherRequester, '10.100.8.1'));
    const assignee = bearer(await loginAs(request, users.assignee, '10.100.8.2'));

    const summary = (await (await request.get(`${apiUrl}/api/approvals/summary`, { headers: priya })).json()) as { canApprove: boolean; pendingCount: number };
    expect(summary).toMatchObject({ canApprove: false, pendingCount: 0 });

    const pending = await request.get(`${apiUrl}/api/approvals/pending`, { headers: assignee });
    expect(pending.status()).toBe(200);
    expect(await pending.json()).toEqual([]);
    expect((await request.get(`${apiUrl}/api/approvals/pending`)).status()).toBe(401);
  });

  test('the approver can read the conversation but not write in it', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.100.9.1'));
    const meera = bearer(await loginAs(request, users.manager, '10.100.9.2'));
    const created = await raiseVpn(request, ravi);

    expect((await request.get(`${apiUrl}/api/requests/${created.id}/comments`, { headers: meera })).status()).toBe(200);
    const post = await request.post(`${apiUrl}/api/requests/${created.id}/comments`, { headers: meera, data: { body: 'Hello', isInternal: false } });
    expect(post.status()).toBe(403);
  });
});

test.describe('an Assignee asks for approval to continue', () => {
  test('the Admin approves and the same Assignee carries on', async ({ request }) => {
    const s = await raiseAssigned(request, '10.100.10');
    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' })).status()).toBe(200);

    const hold = await changeStatus(request, s.assignee, s.id, { toStatus: 'BlockedWaitingForApproval', holdReason: 'Approval', comment: 'Needs sign-off for the spend.' });
    expect(hold.status()).toBe(200);
    const held = (await hold.json()) as VpnView;
    expect(held.status).toBe('BlockedWaitingForApproval');
    expect(held.assigneeName).toBe(s.assigneeName);

    const pending = (await (await request.get(`${apiUrl}/api/approvals/pending`, { headers: s.admin })).json()) as PendingView[];
    expect(pending.find((item) => item.requestId === s.id)).toMatchObject({ kind: 'AssigneeHold', approverType: 'Admin' });

    // The Assignee who asked, and the requester, cannot decide it.
    expect((await approve(request, s.assignee, s.id)).status()).toBe(404);
    expect((await approve(request, s.requester, s.id)).status()).toBe(403);

    const approved = await approve(request, s.admin, s.id, { reason: 'Go ahead.' });
    expect(approved.status()).toBe(200);
    const view = (await approved.json()) as VpnView;
    expect(view.status).toBe('InProgress');
    expect(view.assigneeName).toBe(s.assigneeName);
    expect(view.holdReason).toBeNull();
    expect(view.sla.state).not.toBe('Paused');

    const reference = (await getRequest(request, s.admin, s.id)).reference;
    const first = s.assigneeName.split(' ')[0].toLowerCase();
    await expect
      .poll(async () => (await mailsTo(request, `${first}.assignee@helpdesk.local`, reference)).some((mail) => mail.subject.includes('approval you asked for was granted')), { timeout: 15_000 })
      .toBe(true);
  });

  test('the Admin rejects and the request is closed and cannot be reopened', async ({ request }) => {
    const s = await raiseAssigned(request, '10.100.11');
    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' })).status()).toBe(200);
    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'BlockedWaitingForApproval', holdReason: 'Approval', comment: 'Needs sign-off.' })).status()).toBe(200);

    const rejected = await reject(request, s.admin, s.id, { reason: 'We will not buy this.' });
    expect(rejected.status()).toBe(200);
    expect(((await rejected.json()) as VpnView).status).toBe('Resolved');

    const reopen = await request.post(`${apiUrl}/api/requests/${s.id}/reopen`, { headers: s.requester, data: { reason: 'Please.' } });
    expect(reopen.status()).toBe(409);
  });
});

test.describe('the expiry date of an approved VPN', () => {
  test('is set when the Assignee resolves it, from the start date and the months', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.100.12.1'));
    const meera = bearer(await loginAs(request, users.manager, '10.100.12.2'));
    const created = await raiseVpn(request, ravi, 2);
    const approved = (await (await approve(request, meera, created.id)).json()) as VpnView;

    const assignee = bearer(await loginAs(request, assigneeCredentials(approved.assigneeName!), '10.100.12.3'));
    const resolved = await changeStatus(request, assignee, created.id, { toStatus: 'Resolved', comment: 'VPN account enabled.' });
    expect(resolved.status()).toBe(200);

    const view = (await resolved.json()) as VpnView;
    expect(view.vpnExpiryDate).toBe(lastDayOfAccess(created.vpnStartDate!, 2));
  });
});
