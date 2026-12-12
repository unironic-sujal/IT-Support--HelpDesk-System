import { APIRequestContext, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { SubCategory } from '../support/data';
import { apiUrl, users } from '../support/env';
import { bodyOf, waitForMail } from '../support/mail';
import { RequestView } from '../support/workflow';

interface ApprovalView {
  approverName: string;
  approverType: string;
  decision: string;
  kind: string;
}

interface VpnRequestView extends RequestView {
  vpnStartDate: string | null;
  vpnDurationMonths: number | null;
  vpnReason: string | null;
  vpnExpiryDate: string | null;
  approval: ApprovalView | null;
}

function isoDate(daysFromToday: number): string {
  const date = new Date();
  date.setUTCDate(date.getUTCDate() + daysFromToday);
  return date.toISOString().slice(0, 10);
}

function vpn(overrides: Record<string, unknown> = {}) {
  return {
    title: `VPN for a client project ${Date.now()}`,
    description: 'I need to work from the client site next quarter.',
    subCategoryId: SubCategory.Vpn,
    vpnStartDate: isoDate(7),
    vpnDurationMonths: 3,
    vpnReason: 'Client project that needs the internal systems.',
    ...overrides,
  };
}

async function create(request: APIRequestContext, headers: Record<string, string>, body: object) {
  return request.post(`${apiUrl}/api/requests`, { headers, data: body });
}

test.describe('VPN request and its approval hold', () => {
  test('a valid three-month request waits for the reporting manager, with no assignee and a stopped clock', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.99.1.1'));

    const response = await create(request, ravi, vpn());
    expect(response.status()).toBe(201);
    const created = (await response.json()) as VpnRequestView;

    expect(created.status).toBe('BlockedWaitingForApproval');
    expect(created.holdReason).toBe('Approval');
    expect(created.assigneeName).toBeNull();
    expect(created.sla.state).toBe('Paused');
    expect(created.vpnDurationMonths).toBe(3);
    expect(created.vpnStartDate).toBe(isoDate(7));
    expect(created.vpnReason).toBe('Client project that needs the internal systems.');
    expect(created.vpnExpiryDate).toBeNull();
    expect(created.approval).toMatchObject({ approverName: 'Meera Manager', approverType: 'ReportingManager', decision: 'Pending', kind: 'SubCategoryApproval' });

    const history = await request.get(`${apiUrl}/api/requests/${created.id}/history`, { headers: ravi });
    const events = ((await history.json()) as { eventType: string; actorName: string }[]).map((item) => item.eventType);
    expect(events).toEqual(['Created', 'StatusChanged', 'ApprovalRequested']);
  });

  test('more than three months is refused with the policy message and nothing is saved', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.99.2.1'));
    const title = `VPN six months ${Date.now()}`;

    for (const months of [6, 4, 12]) {
      const response = await create(request, ravi, vpn({ title, vpnDurationMonths: months }));
      expect(response.status(), `${months} months`).toBe(400);
      const message = ((await response.json()).errors.vpnDurationMonths as string[]).join(' ');
      expect(message).toContain('3 months');
      expect(message).toContain('security policy');
    }

    const mine = await request.get(`${apiUrl}/api/requests/mine?search=${encodeURIComponent(title)}`, { headers: ravi });
    expect((await mine.json()).totalCount).toBe(0);
  });

  test('zero, negative and fractional durations, a past start date and a short reason are refused', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.99.2.2'));

    for (const months of [0, -2, 1.5]) {
      const response = await create(request, ravi, vpn({ vpnDurationMonths: months }));
      expect(response.status(), `${months} months`).toBe(400);
      expect((await response.json()).errors.vpnDurationMonths).toBeTruthy();
    }

    const past = await create(request, ravi, vpn({ vpnStartDate: isoDate(-1) }));
    expect(past.status()).toBe(400);
    expect((await past.json()).errors.vpnStartDate).toBeTruthy();

    const short = await create(request, ravi, vpn({ vpnReason: 'too short' }));
    expect(short.status()).toBe(400);
    expect((await short.json()).errors.vpnReason).toBeTruthy();

    const missing = await create(request, ravi, { title: 'VPN with nothing', description: 'Please give me VPN access.', subCategoryId: SubCategory.Vpn });
    expect(missing.status()).toBe(400);
    const errors = (await missing.json()).errors;
    expect(errors.vpnStartDate).toBeTruthy();
    expect(errors.vpnDurationMonths).toBeTruthy();
    expect(errors.vpnReason).toBeTruthy();
  });

  test('today is a valid start date, and one to three whole months are accepted', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.99.2.3'));

    for (const months of [1, 2, 3]) {
      const response = await create(request, ravi, vpn({ vpnStartDate: isoDate(0), vpnDurationMonths: months }));
      expect(response.status(), `${months} months`).toBe(201);
    }
  });

  test('without a reporting manager an Admin is the approver', async ({ request }) => {
    const tara = bearer(await loginAs(request, users.noManager, '10.99.3.1'));

    const created = (await (await create(request, tara, vpn())).json()) as VpnRequestView;

    expect(created.approval).toMatchObject({ approverName: 'Asha Admin', approverType: 'AdminFallback', decision: 'Pending' });
  });

  test('Account & Access waits for approval too, with no expiry fields', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.99.3.2'));

    const response = await create(request, ravi, {
      title: 'Access to the finance folder',
      description: 'I need access to the shared finance folder.',
      subCategoryId: SubCategory.AccountAccess,
      targetSystem: 'Shared finance folder',
      vpnDurationMonths: 6,
    });
    expect(response.status()).toBe(201);
    const created = (await response.json()) as VpnRequestView;

    expect(created.status).toBe('BlockedWaitingForApproval');
    expect(created.assigneeName).toBeNull();
    expect(created.vpnDurationMonths).toBeNull();
    expect(created.approval?.approverName).toBe('Meera Manager');
  });

  test('only the requester, the approver and an Admin can open it; everyone else gets not found', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.99.4.1'));
    const created = (await (await create(request, ravi, vpn())).json()) as VpnRequestView;
    const url = `${apiUrl}/api/requests/${created.id}`;

    const allowed = [
      bearer(await loginAs(request, users.manager, '10.99.4.2')),
      bearer(await loginAs(request, users.admin, '10.99.4.3')),
      ravi,
    ];
    for (const headers of allowed) {
      expect((await request.get(url, { headers })).status()).toBe(200);
    }

    const denied = [
      bearer(await loginAs(request, users.otherRequester, '10.99.4.4')),
      bearer(await loginAs(request, users.assignee, '10.99.4.5')),
    ];
    for (const headers of denied) {
      expect((await request.get(url, { headers })).status()).toBe(404);
    }
  });

  test('the request shows in the Admin Waiting for Approval view and not in any Assignee queue', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.99.5.1'));
    const admin = bearer(await loginAs(request, users.admin, '10.99.5.2'));
    const created = (await (await create(request, ravi, vpn())).json()) as VpnRequestView;

    const waiting = await request.get(`${apiUrl}/api/requests/all?view=WaitingForApproval&pageSize=50`, { headers: admin });
    const rows = (await waiting.json()).items as { id: number }[];
    expect(rows.map((row) => row.id)).toContain(created.id);

    const sam = bearer(await loginAs(request, users.assignee, '10.99.5.3'));
    const queue = await request.get(`${apiUrl}/api/requests/assigned?pageSize=50`, { headers: sam });
    expect(((await queue.json()).items as { id: number }[]).map((row) => row.id)).not.toContain(created.id);
  });

  test('the requester gets a "sent for approval" email and the manager gets the details with a link', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.99.6.1'));
    const created = (await (await create(request, ravi, vpn())).json()) as VpnRequestView;

    const [forRequester] = await waitForMail(request, users.requester.email, created.reference);
    expect(forRequester.subject).toContain('sent for approval');

    const [forManager] = await waitForMail(request, users.manager.email, created.reference);
    expect(forManager.subject).toContain('Approval needed');
    const body = await bodyOf(request, forManager);
    expect(body).toContain('Ravi Requester');
    expect(body).toContain('3 months');
    expect(body).toContain('Client project that needs the internal systems.');
    expect(body).toContain(`/requests/${created.id}`);
  });
});
