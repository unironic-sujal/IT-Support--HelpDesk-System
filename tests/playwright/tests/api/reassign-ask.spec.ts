import { APIRequestContext, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, assigneeCredentials, assigneeNames, users } from '../support/env';
import { bodyOf, mailsTo, waitForMail } from '../support/mail';
import { RequestView, Scenario, getRequest, raiseAssigned, resolveAsAssignee } from '../support/workflow';

const REASON = 'This needs the network team. I only do laptops.';

interface Asked extends RequestView {
  reassignAsk: { askedByName: string; reason: string } | null;
  assigneeOptions: { id: number; fullName: string }[];
}

type Headers = Record<string, string>;

const post = (request: APIRequestContext, headers: Headers, path: string, data: object) =>
  request.post(`${apiUrl}/api/requests/${path}`, { headers, data });

const detail = async (request: APIRequestContext, headers: Headers, id: number) => (await getRequest(request, headers, id)) as Asked;

async function ask(request: APIRequestContext, s: Scenario): Promise<Asked> {
  const { rowVersion } = await getRequest(request, s.assignee, s.id);
  const response = await post(request, s.assignee, `${s.id}/reassign-ask`, { reason: REASON, rowVersion });
  expect(response.status(), await response.text()).toBe(200);
  return (await response.json()) as Asked;
}

const history = async (request: APIRequestContext, headers: Headers, id: number) =>
  ((await (await request.get(`${apiUrl}/api/requests/${id}/history`, { headers })).json()) as { eventType: string }[]).map(
    (entry) => entry.eventType,
  );

const lines = async (request: APIRequestContext, headers: Headers, type: string) =>
  (
    (await (await request.get(`${apiUrl}/api/notifications`, { headers, params: { pageSize: 50 } })).json()) as {
      items: { type: string; requestId: number | null; reference: string }[];
    }
  ).items.filter((item) => item.type === type);

const inView = async (request: APIRequestContext, s: Scenario, reference: string) =>
  (
    (await (
      await request.get(`${apiUrl}/api/requests/all`, { headers: s.admin, params: { view: 'ReassignAsked', search: reference } })
    ).json()) as { totalCount: number }
  ).totalCount;

test.describe('ask to reassign', () => {
  test('the Admins are told why, the request stays put, and the requester sees none of it', async ({ request }) => {
    const s = await raiseAssigned(request, '10.118.1');
    const before = await getRequest(request, s.assignee, s.id);

    const asked = await ask(request, s);

    expect(asked.reassignAsk).toMatchObject({ askedByName: s.assigneeName, reason: REASON });
    expect(asked).toMatchObject({ assigneeName: s.assigneeName, status: before.status, sla: { dueAt: before.sla.dueAt } });
    expect(await inView(request, s, before.reference)).toBe(1);

    const mails = (await waitForMail(request, users.admin.email, before.reference)).filter((mail) =>
      mail.subject.includes('asks to reassign'),
    );
    expect(mails).toHaveLength(1);
    expect(await bodyOf(request, mails[0])).toContain('I only do laptops.');
    expect((await lines(request, s.admin, 'ReassignAsked')).filter((line) => line.requestId === s.id)).toHaveLength(1);

    const seen = await request.get(`${apiUrl}/api/requests/${s.id}`, { headers: s.requester });
    expect(await seen.text()).not.toContain('laptops');
    expect(((await seen.json()) as Asked).reassignAsk).toBeNull();
    expect(await history(request, s.requester, s.id)).not.toContain('ReassignAsked');
    expect(await history(request, s.assignee, s.id)).toContain('ReassignAsked');
    expect((await mailsTo(request, users.requester.email, before.reference)).filter((mail) => /reassign/i.test(mail.subject))).toHaveLength(
      0,
    );
  });

  test('reassigning answers it: the one who asked is told and loses the request, the next one can read why', async ({ request }) => {
    const s = await raiseAssigned(request, '10.118.2');
    const { reference } = await ask(request, s);
    const admin = await detail(request, s.admin, s.id);
    const nextName = assigneeNames.find((name) => name !== s.assigneeName)!;
    const assigneeId = admin.assigneeOptions.find((option) => option.fullName === nextName)!.id;

    const response = await post(request, s.admin, `${s.id}/assign`, { assigneeId, rowVersion: admin.rowVersion });

    expect(response.status(), await response.text()).toBe(200);
    expect(((await response.json()) as Asked).reassignAsk).toBeNull();
    expect(await inView(request, s, reference)).toBe(0);
    expect((await request.get(`${apiUrl}/api/requests/${s.id}`, { headers: s.assignee })).status()).toBe(404);
    expect(
      (await lines(request, s.assignee, 'ReassignAccepted')).filter((line) => line.reference === reference && line.requestId === null),
    ).toHaveLength(1);
    const next = bearer(await loginAs(request, assigneeCredentials(nextName), '10.118.2.9'));
    expect(await history(request, next, s.id)).toContain('ReassignAsked');
  });

  test('an Admin can leave it, with an answer, and it can be asked again and taken back', async ({ request }) => {
    const s = await raiseAssigned(request, '10.118.3');
    const asked = await ask(request, s);

    expect((await post(request, s.admin, `${s.id}/reassign-ask/decline`, { reason: '  ', rowVersion: asked.rowVersion })).status()).toBe(
      400,
    );
    const declined = await post(request, s.admin, `${s.id}/reassign-ask/decline`, {
      reason: 'Please keep it, I will help.',
      rowVersion: asked.rowVersion,
    });
    expect(declined.status(), await declined.text()).toBe(200);
    await expect
      .poll(
        async () =>
          (await mailsTo(request, assigneeCredentials(s.assigneeName).email, asked.reference)).filter((mail) =>
            mail.subject.includes('stays with you'),
          ).length,
        { timeout: 15_000 },
      )
      .toBe(1);

    const again = await ask(request, s);
    expect((await post(request, s.assignee, `${s.id}/reassign-ask`, { reason: REASON })).status()).toBe(409);
    expect((await post(request, s.assignee, `${s.id}/reassign-ask/withdraw`, { rowVersion: again.rowVersion })).status()).toBe(200);
    expect((await detail(request, s.admin, s.id)).reassignAsk).toBeNull();
    expect((await post(request, s.admin, `${s.id}/reassign-ask/decline`, { reason: 'Too late.' })).status()).toBe(409);
  });

  test('a decision on an old copy of the request is refused, and resolving it ends the question', async ({ request }) => {
    const s = await raiseAssigned(request, '10.118.4');
    const stale = (await getRequest(request, s.admin, s.id)).rowVersion;
    const { reference } = await ask(request, s);

    expect((await post(request, s.admin, `${s.id}/reassign-ask/decline`, { reason: 'Keep it.', rowVersion: stale })).status()).toBe(409);
    expect(await inView(request, s, reference)).toBe(1);

    await resolveAsAssignee(request, s);
    expect((await detail(request, s.admin, s.id)).reassignAsk).toBeNull();
    expect(await inView(request, s, reference)).toBe(0);
    expect((await post(request, s.assignee, `${s.id}/reassign-ask`, { reason: REASON })).status()).toBe(409);
  });

  test('questions sent at the same moment leave one, and the others are told so', async ({ request }) => {
    const s = await raiseAssigned(request, '10.118.5');

    const answers = await Promise.all(
      Array.from({ length: 8 }, () => post(request, s.assignee, `${s.id}/reassign-ask`, { reason: REASON })),
    );

    expect(answers.map((answer) => answer.status()).sort()).toEqual([200, ...Array<number>(7).fill(409)]);
    expect((await history(request, s.admin, s.id)).filter((type) => type === 'ReassignAsked')).toHaveLength(1);
  });
});
