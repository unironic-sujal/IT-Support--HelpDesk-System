import { APIRequestContext, expect, test } from '@playwright/test';
import { apiUrl, users } from '../support/env';
import { bodyOf, mailsTo } from '../support/mail';
import { changeStatus, raiseAssigned } from '../support/workflow';

type Scenario = Awaited<ReturnType<typeof raiseAssigned>>;

interface Line {
  type: string;
  title: string;
  requestId: number | null;
}

async function holdForInformation(request: APIRequestContext, ipBase: string): Promise<Scenario> {
  const scenario = await raiseAssigned(request, ipBase);
  expect((await changeStatus(request, scenario.assignee, scenario.id, { toStatus: 'InProgress' })).status()).toBe(200);
  const held = await changeStatus(request, scenario.assignee, scenario.id, {
    toStatus: 'BlockedWaitingForApproval',
    holdReason: 'Information',
    comment: 'Which laptop model is it?',
  });
  expect(held.status(), await held.text()).toBe(200);
  return scenario;
}

// Four days is at least two working days whatever day of the week it is.
const backdateHold = (request: APIRequestContext, id: number, days = 4) =>
  request.post(`${apiUrl}/api/test/requests/${id}/backdate-hold?days=${days}`);

const runReminders = async (request: APIRequestContext) => {
  const response = await request.post(`${apiUrl}/api/test/reminders/run`);
  expect(response.status()).toBe(200);
  return ((await response.json()) as { replySent: number }).replySent;
};

const reminderLines = async (request: APIRequestContext, scenario: Scenario) => {
  const response = await request.get(`${apiUrl}/api/notifications`, { headers: scenario.requester, params: { pageSize: 50 } });
  expect(response.status()).toBe(200);
  const items = ((await response.json()) as { items: Line[] }).items;
  return items.filter((item) => item.requestId === scenario.id && item.type === 'ReplyReminder');
};

const reminderMails = async (request: APIRequestContext, reference: string) =>
  (await mailsTo(request, users.requester.email, reference)).filter((mail) =>
    mail.subject.includes('Reminder: support is waiting for your reply'),
  );

test.describe('the reply reminder', () => {
  test('a fresh question gets no reminder, an old one gets exactly one email and one bell line', async ({ request }) => {
    const scenario = await holdForInformation(request, '10.105.90');
    const reference = (await (await request.get(`${apiUrl}/api/requests/${scenario.id}`, { headers: scenario.requester })).json())
      .reference as string;

    await runReminders(request);
    expect(await reminderLines(request, scenario)).toHaveLength(0);

    expect((await backdateHold(request, scenario.id)).status()).toBe(204);
    await runReminders(request); // the background worker may have got there first: either way it is sent once

    await expect.poll(async () => (await reminderLines(request, scenario)).length, { timeout: 15_000 }).toBe(1);
    expect((await reminderLines(request, scenario))[0].title).toBe('Support is still waiting for your reply');
    await expect.poll(async () => (await reminderMails(request, reference)).length, { timeout: 15_000 }).toBe(1);
    const [mail] = await reminderMails(request, reference);
    const body = await bodyOf(request, mail);
    expect(body).toContain('Which laptop model is it?');
    expect(body).toContain(`/requests/${scenario.id}`);

    // Running the job again, as a restart would, does not send it twice.
    expect(await runReminders(request)).toBe(0);
    await new Promise((resolve) => setTimeout(resolve, 1000));
    expect(await reminderLines(request, scenario)).toHaveLength(1);
    expect(await reminderMails(request, reference)).toHaveLength(1);
  });

  test('a Requester who has already answered is not reminded', async ({ request }) => {
    const scenario = await holdForInformation(request, '10.105.91');
    expect((await backdateHold(request, scenario.id)).status()).toBe(204);
    const answered = await request.post(`${apiUrl}/api/requests/${scenario.id}/comments`, {
      headers: scenario.requester,
      data: { body: 'It is a ThinkPad T14.', isInternal: false },
    });
    expect(answered.status()).toBe(201);

    await runReminders(request);
    await new Promise((resolve) => setTimeout(resolve, 1000));
    expect(await reminderLines(request, scenario)).toHaveLength(0);
  });

  test('a request on hold for an approval or a third party is not reminded', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.105.92');
    expect((await changeStatus(request, scenario.assignee, scenario.id, { toStatus: 'InProgress' })).status()).toBe(200);
    const held = await changeStatus(request, scenario.assignee, scenario.id, {
      toStatus: 'BlockedWaitingForApproval',
      holdReason: 'ThirdParty',
      comment: 'Waiting for the vendor.',
    });
    expect(held.status(), await held.text()).toBe(200);
    expect((await backdateHold(request, scenario.id)).status()).toBe(404);

    await runReminders(request);
    expect(await reminderLines(request, scenario)).toHaveLength(0);
  });

  test('backdating a request that is not waiting for the Requester is a 404', async ({ request }) => {
    expect((await backdateHold(request, 999999)).status()).toBe(404);
  });
});
