import { APIRequestContext, APIResponse, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, users } from '../support/env';
import { changeStatus, raiseAssigned, resolveAsAssignee } from '../support/workflow';

/**
 * The same change sent eight times at the same moment. Every call passes the check before any of them has saved, so it is the database
 * that lets one through. The others must be told what happened (409), never get a server error.
 */
const BURST = 8;
const run = Date.now().toString(36);

const burst = (send: () => Promise<APIResponse>) => Promise.all(Array.from({ length: BURST }, send));
const oneOf = (success: number) => [success, ...Array<number>(BURST - 1).fill(409)];
const statuses = (answers: APIResponse[]) => answers.map((answer) => answer.status()).sort();

/** The messages of the calls that lost, each one once. */
async function refusals(answers: APIResponse[]): Promise<string[]> {
  const lost = answers.filter((answer) => answer.status() === 409);
  return [...new Set(await Promise.all(lost.map(async (answer) => ((await answer.json()) as { detail: string }).detail)))];
}

const asAdmin = async (request: APIRequestContext, ip: string) => bearer(await loginAs(request, users.admin, ip));

const subCategory = (name: string, isActive = false) => ({
  name,
  description: 'Created by the simultaneous changes tests.',
  defaultPriority: 'Medium',
  minimumPriority: 'Low',
  requiresApproval: false,
  assetTagRule: 'Hidden',
  deviceTypeRule: 'Hidden',
  requiresTargetSystem: false,
  requiresVpnDetails: false,
  isOutage: false,
  isActive,
});

test.describe('the same change sent several times at once', () => {
  test('a hold for approval asks for one approval', async ({ request }) => {
    const s = await raiseAssigned(request, '10.123.1');
    expect((await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' })).status()).toBe(200);

    const answers = await burst(() =>
      changeStatus(request, s.assignee, s.id, {
        toStatus: 'BlockedWaitingForApproval',
        holdReason: 'Approval',
        comment: 'Needs sign-off.',
      }),
    );

    expect(statuses(answers)).toEqual(oneOf(200));
    const pending = (await (await request.get(`${apiUrl}/api/approvals/pending`, { headers: s.admin })).json()) as { requestId: number }[];
    expect(pending.filter((item) => item.requestId === s.id)).toHaveLength(1);
  });

  test('a rating is saved once', async ({ request }) => {
    const s = await raiseAssigned(request, '10.123.2');
    await resolveAsAssignee(request, s);

    const answers = await burst(() =>
      request.put(`${apiUrl}/api/requests/${s.id}/rating`, { headers: s.requester, data: { score: 5, comment: null } }),
    );

    // A call that starts after the first one has finished replaces the rating, which is allowed: only an error is not.
    expect(statuses(answers)[0]).toBe(200);
    expect(answers.every((answer) => [200, 409].includes(answer.status()))).toBe(true);
  });

  test('a new sub-category gets its name once, and the others are told the name is taken', async ({ request }) => {
    const admin = await asAdmin(request, '10.123.3.1');
    const url = `${apiUrl}/api/admin/catalog/sub-categories`;

    const answers = await burst(() => request.post(url, { headers: admin, data: subCategory(`Pw Burst ${run}`) }));
    const created = answers.filter((answer) => answer.status() === 201);
    for (const answer of created) {
      await request.delete(`${url}/${((await answer.json()) as { id: number }).id}`, { headers: admin });
    }

    expect(statuses(answers)).toEqual(oneOf(201));
    expect(await refusals(answers)).toEqual(['Another sub-category already has this name.']);
  });

  test('a new account gets its email address once, and the others are told the address is taken', async ({ request }) => {
    const admin = await asAdmin(request, '10.123.4.1');

    const answers = await burst(() =>
      request.post(`${apiUrl}/api/admin/users`, {
        headers: admin,
        data: {
          fullName: `Burst Person ${run}`,
          email: `burst.${run}@helpdesk.local`,
          role: 'Requester',
          department: 'Testing',
          reportingManagerId: null,
          password: 'Temp_Pass_9#',
          isActive: false,
        },
      }),
    );

    expect(statuses(answers)).toEqual(oneOf(201));
    expect(await refusals(answers)).toEqual(['Another user already has this email address.']);
  });

  test('linking an Assignee to a sub-category never ends in a server error', async ({ request }) => {
    const admin = await asAdmin(request, '10.123.5.1');
    const subCategories = `${apiUrl}/api/admin/catalog/sub-categories`;
    const created = await request.post(subCategories, { headers: admin, data: subCategory(`Pw Burst Link ${run}`, true) });
    expect(created.status(), await created.text()).toBe(201);
    const { id } = (await created.json()) as { id: number };

    try {
      const routing = (await (await request.get(`${apiUrl}/api/admin/routing`, { headers: admin })).json()) as {
        assignees: { id: number; isAvailable: boolean; subCategoryIds: number[] }[];
      };
      const [person] = routing.assignees;
      const change = { id: person.id, isAvailable: person.isAvailable, subCategoryIds: [...person.subCategoryIds, id] };

      const answers = await burst(() => request.put(`${apiUrl}/api/admin/routing`, { headers: admin, data: { assignees: [change] } }));

      // A call that starts after the first one has finished finds the link there and has nothing to do.
      expect(statuses(answers)[0]).toBe(200);
      expect(answers.every((answer) => [200, 409].includes(answer.status()))).toBe(true);
    } finally {
      // Removing the sub-category takes the link with it.
      await request.delete(`${subCategories}/${id}`, { headers: admin });
    }
  });

  test('signing out ends the token and is not an error the second time', async ({ request }) => {
    const headers = await asAdmin(request, '10.123.6.1');

    const answers = await burst(() => request.post(`${apiUrl}/api/auth/logout`, { headers }));

    // A call that arrives after the first one has finished is refused at the door: the token no longer works.
    expect(statuses(answers)[0]).toBe(204);
    expect(answers.every((answer) => [204, 401].includes(answer.status()))).toBe(true);
    expect((await request.get(`${apiUrl}/api/auth/me`, { headers })).status()).toBe(401);
  });
});
