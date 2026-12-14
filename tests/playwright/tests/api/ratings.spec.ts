import { APIRequestContext, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, users } from '../support/env';
import { getRequest, raiseAssigned, resolveAsAssignee } from '../support/workflow';

type Headers = Record<string, string>;

interface Rated {
  actions: string[];
  rowVersion: string;
  rating: { score: number; comment: string | null; ratedAt: string } | null;
}

const rate = (request: APIRequestContext, headers: Headers, id: number, body: object) =>
  request.put(`${apiUrl}/api/requests/${id}/rating`, { headers, data: body });

const detail = async (request: APIRequestContext, headers: Headers, id: number) => (await getRequest(request, headers, id)) as unknown as Rated;

test.describe('Rating the resolution', () => {
  test('the Requester rates a resolved request, and the Requester, the Assignee and an Admin all see it', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.106.10');
    await resolveAsAssignee(request, scenario);
    expect((await detail(request, scenario.requester, scenario.id)).actions).toContain('Rate');

    const response = await rate(request, scenario.requester, scenario.id, { score: 4, comment: '  Quick and polite.  ' });

    expect(response.status(), await response.text()).toBe(200);
    expect(((await response.json()) as Rated).rating).toMatchObject({ score: 4, comment: 'Quick and polite.' });
    for (const who of [scenario.requester, scenario.assignee, scenario.admin]) {
      expect((await detail(request, who, scenario.id)).rating).toMatchObject({ score: 4, comment: 'Quick and polite.' });
    }

    const history = (await (await request.get(`${apiUrl}/api/requests/${scenario.id}/history`, { headers: scenario.requester })).json()) as { eventType: string; newValue: string | null; reason: string | null }[];
    expect(history.filter((entry) => entry.eventType === 'Rated')).toMatchObject([{ newValue: '4', reason: 'Quick and polite.' }]);
  });

  test('only the Requester of a resolved request is offered the rating', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.106.11');
    expect((await detail(request, scenario.requester, scenario.id)).actions).not.toContain('Rate');

    await resolveAsAssignee(request, scenario);

    expect((await detail(request, scenario.requester, scenario.id)).actions).toContain('Rate');
    expect((await detail(request, scenario.assignee, scenario.id)).actions).not.toContain('Rate');
    expect((await detail(request, scenario.admin, scenario.id)).actions).not.toContain('Rate');
  });

  test('refuses everyone else, an unresolved request and a bad value, and saves nothing', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.106.12');
    const stranger = bearer(await loginAs(request, users.otherRequester, '10.106.12.8'));

    expect((await rate(request, scenario.requester, scenario.id, { score: 5 })).status(), 'not resolved yet').toBe(409);
    await resolveAsAssignee(request, scenario);

    expect((await rate(request, {}, scenario.id, { score: 5 })).status(), 'signed out').toBe(401);
    expect((await rate(request, stranger, scenario.id, { score: 5 })).status(), 'another Requester').toBe(404);
    expect((await rate(request, scenario.assignee, scenario.id, { score: 5 })).status(), 'the Assignee').toBe(403);
    expect((await rate(request, scenario.admin, scenario.id, { score: 5 })).status(), 'an Admin').toBe(403);
    expect((await rate(request, scenario.requester, 999999, { score: 5 })).status(), 'no such request').toBe(404);

    for (const body of [{ score: 0 }, { score: 6 }, { score: 3, comment: 'x'.repeat(501) }]) {
      const bad = await rate(request, scenario.requester, scenario.id, body);
      expect(bad.status(), JSON.stringify(body).slice(0, 40)).toBe(400);
      expect(Object.keys(((await bad.json()) as { errors: object }).errors)[0].toLowerCase()).toMatch(/score|comment/);
    }

    expect((await detail(request, scenario.requester, scenario.id)).rating).toBeNull();
  });

  test('rating again replaces the rating, and reopening clears it so the next resolution is rated afresh', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.106.13');
    await resolveAsAssignee(request, scenario);
    await rate(request, scenario.requester, scenario.id, { score: 2, comment: 'Slow.' });

    const second = await rate(request, scenario.requester, scenario.id, { score: 5, comment: null });
    expect(((await second.json()) as Rated).rating).toMatchObject({ score: 5, comment: null });

    const current = await detail(request, scenario.requester, scenario.id);
    const reopened = await request.post(`${apiUrl}/api/requests/${scenario.id}/reopen`, { headers: scenario.requester, data: { reason: 'Still broken.', rowVersion: current.rowVersion } });
    expect(reopened.status(), await reopened.text()).toBe(200);
    expect(((await reopened.json()) as Rated).rating).toBeNull();
    expect((await rate(request, scenario.requester, scenario.id, { score: 5 })).status()).toBe(409);

    await resolveAsAssignee(request, scenario);
    expect((await rate(request, scenario.requester, scenario.id, { score: 3 })).status()).toBe(200);

    const history = (await (await request.get(`${apiUrl}/api/requests/${scenario.id}/history`, { headers: scenario.requester })).json()) as { eventType: string; oldValue: string | null; newValue: string | null }[];
    expect(history.filter((entry) => entry.eventType === 'Rated').map((entry) => [entry.oldValue, entry.newValue])).toEqual([
      [null, '2'],
      ['2', '5'],
      [null, '3'],
    ]);
  });

  test('the Assignee finds the rating in the bell, and the Requester who gave it does not', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.106.14');
    await resolveAsAssignee(request, scenario);

    await rate(request, scenario.requester, scenario.id, { score: 5, comment: 'Great work.' });

    const lines = async (headers: Headers) =>
      ((await (await request.get(`${apiUrl}/api/notifications`, { headers, params: { pageSize: 50 } })).json()) as { items: { type: string; title: string; body: string | null; requestId: number }[] }).items.filter(
        (item) => item.requestId === scenario.id && item.type === 'Rated',
      );
    expect(await lines(scenario.assignee)).toMatchObject([{ title: 'Ravi Requester rated the resolution 5 of 5', body: 'Great work.' }]);
    expect(await lines(scenario.requester)).toHaveLength(0);
  });

  test('the dashboard reports the average of the last thirty days', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.106.15');
    await resolveAsAssignee(request, scenario);
    await rate(request, scenario.requester, scenario.id, { score: 5 });

    const response = await request.get(`${apiUrl}/api/admin/reports/dashboard`, { headers: scenario.admin });
    const { satisfaction } = (await response.json()) as { satisfaction: { average: number; count: number; windowDays: number } };

    expect(satisfaction.windowDays).toBe(30);
    expect(satisfaction.count).toBeGreaterThanOrEqual(1);
    expect(satisfaction.average).toBeGreaterThanOrEqual(1);
    expect(satisfaction.average).toBeLessThanOrEqual(5);
  });
});
