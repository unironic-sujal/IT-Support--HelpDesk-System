import { APIRequestContext, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { SubCategory } from '../support/data';
import { apiUrl, users } from '../support/env';
import { bodyOf, mailsTo, waitForMail } from '../support/mail';

function isoDate(daysFromToday: number): string {
  const date = new Date();
  date.setUTCDate(date.getUTCDate() + daysFromToday);
  return date.toISOString().slice(0, 10);
}

async function raiseVpn(request: APIRequestContext, headers: Record<string, string>) {
  const response = await request.post(`${apiUrl}/api/requests`, {
    headers,
    data: {
      title: `VPN reminder check ${Date.now()}`,
      description: 'I need to work from the client site next quarter.',
      subCategoryId: SubCategory.Vpn,
      vpnStartDate: isoDate(7),
      vpnDurationMonths: 3,
      vpnReason: 'Client project that needs the internal systems.',
    },
  });
  expect(response.status()).toBe(201);
  return (await response.json()) as { id: number; reference: string };
}

const backdate = (request: APIRequestContext, id: number, days: number) =>
  request.post(`${apiUrl}/api/test/requests/${id}/backdate-approval?days=${days}`);

const runReminders = async (request: APIRequestContext) => {
  const response = await request.post(`${apiUrl}/api/test/reminders/run`);
  expect(response.status()).toBe(200);
  return ((await response.json()) as { sent: number }).sent;
};

const reminderMails = async (request: APIRequestContext, reference: string, to = users.manager.email) =>
  (await mailsTo(request, to, reference)).filter((mail) => mail.subject.includes('Reminder'));

test.describe('the approval reminder', () => {
  test('a fresh approval gets no reminder, an old one gets exactly one, and the approver sees it flagged', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.100.40.1'));
    const meera = bearer(await loginAs(request, users.manager, '10.100.40.2'));
    const created = await raiseVpn(request, ravi);
    await waitForMail(request, users.manager.email, created.reference);

    // Nothing is due yet, so running the job sends nothing for this request.
    await runReminders(request);
    expect(await reminderMails(request, created.reference)).toHaveLength(0);
    const fresh = (await (await request.get(`${apiUrl}/api/approvals/pending`, { headers: meera })).json()) as { requestId: number; isOverdue: boolean }[];
    expect(fresh.find((item) => item.requestId === created.id)?.isOverdue).toBe(false);

    // Ten days is at least two working days whatever day of the week it is.
    expect((await backdate(request, created.id, 10)).status()).toBe(204);
    const overdue = (await (await request.get(`${apiUrl}/api/approvals/pending`, { headers: meera })).json()) as { requestId: number; isOverdue: boolean }[];
    expect(overdue.find((item) => item.requestId === created.id)?.isOverdue).toBe(true);

    await runReminders(request); // the background worker may have got there first: either way it is sent once
    const mails = await (async () => {
      await expect.poll(async () => (await reminderMails(request, created.reference)).length, { timeout: 15_000 }).toBe(1);
      return reminderMails(request, created.reference);
    })();
    expect(mails[0].subject).toContain('Reminder: approval needed for Ravi Requester');
    expect(await bodyOf(request, mails[0])).toContain(`/requests/${created.id}`);

    // Running the job again, as a restart would, does not send it twice.
    expect(await runReminders(request)).toBe(0);
    await new Promise((resolve) => setTimeout(resolve, 1000));
    expect(await reminderMails(request, created.reference)).toHaveLength(1);
  });

  test('a decided approval is not reminded', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.100.41.1'));
    const meera = bearer(await loginAs(request, users.manager, '10.100.41.2'));
    const created = await raiseVpn(request, ravi);
    expect((await backdate(request, created.id, 10)).status()).toBe(204);
    const rejected = await request.post(`${apiUrl}/api/requests/${created.id}/reject`, { headers: meera, data: { reason: 'Not needed.' } });
    expect(rejected.status()).toBe(200);

    await runReminders(request);
    await new Promise((resolve) => setTimeout(resolve, 1000));
    expect(await reminderMails(request, created.reference)).toHaveLength(0);
  });

  test('the Admin is reminded when the requester has no manager', async ({ request }) => {
    const tara = bearer(await loginAs(request, users.noManager, '10.100.42.1'));
    const created = await raiseVpn(request, tara);
    expect((await backdate(request, created.id, 10)).status()).toBe(204);

    await runReminders(request);
    await expect.poll(async () => (await reminderMails(request, created.reference, users.admin.email)).length, { timeout: 15_000 }).toBe(1);
  });

  test('backdating a request with no waiting approval is a 404', async ({ request }) => {
    const response = await backdate(request, 999999, 1);
    expect(response.status()).toBe(404);
  });
});
