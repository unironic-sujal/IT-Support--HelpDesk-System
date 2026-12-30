import { APIRequestContext, expect, test } from '@playwright/test';
import { apiUrl, assigneeCredentials } from '../support/env';
import { bodyOf, mailsTo, waitForMail } from '../support/mail';
import { Scenario, changeStatus, getRequest, raiseAssigned } from '../support/workflow';

interface Line {
  type: string;
  title: string;
  requestId: number | null;
}

/** The outage is High: 8 hours, at risk after 6h 24m. */
const backdateSla = (request: APIRequestContext, id: number, minutes: number) =>
  request.post(`${apiUrl}/api/test/requests/${id}/backdate-sla?minutes=${minutes}`);

const runReminders = async (request: APIRequestContext) => expect((await request.post(`${apiUrl}/api/test/reminders/run`)).status()).toBe(200);

const warningLines = async (request: APIRequestContext, scenario: Scenario) => {
  const response = await request.get(`${apiUrl}/api/notifications`, { headers: scenario.assignee, params: { pageSize: 50 } });
  expect(response.status()).toBe(200);
  const items = ((await response.json()) as { items: Line[] }).items;
  return items.filter((item) => item.requestId === scenario.id && item.type.startsWith('Sla')).map((item) => item.type);
};

test.describe('the service level warnings', () => {
  test('the Assignee is warned once when a request becomes at risk and once when it is overdue', async ({ request }) => {
    const s = await raiseAssigned(request, '10.112.1', 'outage');
    const reference = (await getRequest(request, s.assignee, s.id)).reference;
    const email = assigneeCredentials(s.assigneeName).email;
    const warnings = async () => (await mailsTo(request, email, reference)).filter((mail) => /At risk|Overdue/.test(mail.subject));

    await runReminders(request);
    expect(await warningLines(request, s)).toEqual([]);

    expect((await backdateSla(request, s.id, 400)).status()).toBe(204);
    await runReminders(request); // the background worker may have got there first: either way it is sent once
    await runReminders(request);
    await expect.poll(() => warningLines(request, s), { timeout: 15_000 }).toEqual(['SlaAtRisk']);
    await expect.poll(async () => (await warnings()).length, { timeout: 15_000 }).toBe(1);
    const [mail] = await warnings();
    expect(mail.subject).toMatch(/At risk: 1h (19|20)m left/);
    expect(await bodyOf(request, mail)).toContain(`/requests/${s.id}`);

    expect((await backdateSla(request, s.id, 200)).status()).toBe(204);
    await runReminders(request);
    await runReminders(request);
    await expect.poll(() => warningLines(request, s), { timeout: 15_000 }).toEqual(['SlaOverdue', 'SlaAtRisk']);
    await expect.poll(async () => (await warnings()).length, { timeout: 15_000 }).toBe(2);
  });

  test('a request on hold is not warned about', async ({ request }) => {
    const s = await raiseAssigned(request, '10.112.2', 'outage');
    const reference = (await getRequest(request, s.assignee, s.id)).reference;
    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' })).status()).toBe(200);
    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'BlockedWaitingForApproval', holdReason: 'ThirdParty' })).status()).toBe(200);
    await waitForMail(request, assigneeCredentials(s.assigneeName).email, reference); // the assignment email: the mail server is working

    // A stopped clock cannot be moved, and there is nothing to warn about.
    expect((await backdateSla(request, s.id, 600)).status()).toBe(404);
    await runReminders(request);
    expect(await warningLines(request, s)).toEqual([]);
  });
});
