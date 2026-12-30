import { APIRequestContext, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { apiUrl, users } from '../support/env';
import { getRequest, raiseAssigned, resolveAsAssignee } from '../support/workflow';

interface Candidate {
  assigneeId: number;
  fullName: string;
  rank: number;
  isRecommended: boolean;
  isCurrent: boolean;
  isAvailable: boolean;
  linkedToSubCategory: boolean;
  openRequests: number;
  overdueRequests: number;
  resolvedSimilar: number;
  ratingCount: number;
  averageRating: number | null;
  reason: string | null;
  handedBack: boolean;
}

interface Suggestions {
  candidates: Candidate[];
  recommendedAssigneeId: number | null;
  source: 'ai' | 'basic';
  label: string;
  interactionId: number | null;
  windowDays: number;
  note: string | null;
}

interface Dashboard {
  aiUsage: { windowDays: number; intakeEnabled: boolean; suggestionsEnabled: boolean; suggestions: number; suggestionsUsed: number } | null;
}

const suggestionsUrl = (id: number) => `${apiUrl}/api/requests/${id}/assignee-suggestions`;

async function asAdmin(request: APIRequestContext, ip: string): Promise<Record<string, string>> {
  return { ...bearer(await loginAs(request, users.admin, ip)), 'X-Forwarded-For': ip };
}

async function suggest(request: APIRequestContext, headers: Record<string, string>, id: number): Promise<Suggestions> {
  const response = await request.get(suggestionsUrl(id), { headers });
  expect(response.status(), await response.text()).toBe(200);
  return (await response.json()) as Suggestions;
}

test.describe('Assignee suggestion (Admin)', () => {
  test("is for the Admin only, and a request outside someone's view does not exist for them", async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.106.51');
    const withIp = (headers: Record<string, string>, ip: string) => ({ ...headers, 'X-Forwarded-For': ip });

    expect((await request.get(suggestionsUrl(scenario.id), { headers: { 'X-Forwarded-For': '10.106.51.10' } })).status()).toBe(401);
    expect((await request.get(suggestionsUrl(scenario.id), { headers: withIp(scenario.requester, '10.106.51.11') })).status()).toBe(403);
    expect((await request.get(suggestionsUrl(scenario.id), { headers: withIp(scenario.assignee, '10.106.51.12') })).status()).toBe(403);

    const stranger = bearer(await loginAs(request, users.otherRequester, '10.106.51.13'));
    expect((await request.get(suggestionsUrl(scenario.id), { headers: withIp(stranger, '10.106.51.13') })).status()).toBe(404);
    expect((await request.get(suggestionsUrl(99999999), { headers: withIp(scenario.admin, '10.106.51.14') })).status()).toBe(404);
  });

  test('ranks every Assignee, picks one who can take it, never the current holder, and says where the wording came from', async ({
    request,
  }) => {
    const scenario = await raiseAssigned(request, '10.106.53');
    const admin = await asAdmin(request, '10.106.53.4');

    const result = await suggest(request, admin, scenario.id);

    expect(result.candidates.length).toBeGreaterThanOrEqual(2);
    expect(result.candidates.map((item) => item.rank)).toEqual(result.candidates.map((_, index) => index + 1));
    expect(['ai', 'basic']).toContain(result.source);
    expect(result.label).toBe(result.source === 'ai' ? 'AI suggestion' : 'Basic suggestion');
    expect(result.windowDays).toBe(90);

    const holder = result.candidates.filter((item) => item.isCurrent);
    expect(holder).toHaveLength(1);
    expect(holder[0].fullName).toBe(scenario.assigneeName);
    expect(holder[0].isRecommended).toBe(false);

    const picks = result.candidates.filter((item) => item.isRecommended);
    if (picks.length === 1) {
      const [pick] = picks;
      expect(result.recommendedAssigneeId).toBe(pick.assigneeId);
      expect(pick.isAvailable && pick.linkedToSubCategory && !pick.isCurrent).toBe(true);
      expect(pick.reason).toBeTruthy();
      expect(result.interactionId).toBeGreaterThan(0);
      for (const other of result.candidates.filter((item) => item.isAvailable && item.linkedToSubCategory && !item.isCurrent)) {
        expect(other.openRequests).toBeGreaterThanOrEqual(pick.openRequests);
      }
    } else {
      expect(picks).toHaveLength(0);
      expect(result.recommendedAssigneeId).toBeNull();
      expect(result.note).toBeTruthy();
    }
  });

  test('someone who asked to have a request taken off them is not suggested for it again', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.140.5');
    const admin = { ...scenario.admin, 'X-Forwarded-For': '10.140.5.4' };
    const before = await suggest(request, admin, scenario.id);
    const first = before.candidates.find((item) => item.isCurrent)!;
    const next = before.candidates.find((item) => !item.isCurrent)!;

    const asked = await request.post(`${apiUrl}/api/requests/${scenario.id}/reassign-ask`, {
      headers: scenario.assignee,
      data: { reason: 'I do not know this model.' },
    });
    expect(asked.status(), await asked.text()).toBe(200);
    const moved = await request.post(`${apiUrl}/api/requests/${scenario.id}/assign`, { headers: admin, data: { assigneeId: next.assigneeId } });
    expect(moved.status(), await moved.text()).toBe(200);

    const after = await suggest(request, admin, scenario.id);

    expect(after.candidates.find((item) => item.assigneeId === first.assigneeId)?.handedBack).toBe(true);
    expect(after.recommendedAssigneeId).not.toBe(first.assigneeId);
  });

  test('wording is made of the real numbers, whichever provider is behind it', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.106.54');
    const admin = await asAdmin(request, '10.106.54.4');

    const result = await suggest(request, admin, scenario.id);
    const pick = result.candidates.find((item) => item.isRecommended);
    test.skip(!pick, 'Nobody else can take this request right now.');

    const numbers = (pick!.reason ?? '').match(/\d+(?:\.\d+)?/g) ?? [];
    const allowed = new Set([
      String(pick!.openRequests),
      String(pick!.overdueRequests),
      String(pick!.resolvedSimilar),
      String(result.windowDays),
      pick!.averageRating === null ? '' : pick!.averageRating.toFixed(1),
    ]);
    for (const number of numbers) {
      expect(allowed.has(number), `${number} in "${pick!.reason}"`).toBe(true);
    }
    expect(pick!.reason).not.toMatch(/[<>]/);
    expect(pick!.reason).not.toContain(pick!.fullName);
  });

  test('a resolved request cannot be assigned, so there is nothing to suggest', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.106.55');
    await resolveAsAssignee(request, scenario);
    const admin = await asAdmin(request, '10.106.55.4');

    const response = await request.get(suggestionsUrl(scenario.id), { headers: admin });

    expect(response.status()).toBe(409);
  });

  test('assigning the pick counts the suggestion as used, and a wrong id is ignored without hurting the assignment', async ({
    request,
  }) => {
    const first = await raiseAssigned(request, '10.106.56');
    const admin = await asAdmin(request, '10.106.56.4');
    const before = await request.get(`${apiUrl}/api/admin/reports/dashboard`, { headers: admin });
    const usedBefore = ((await before.json()) as Dashboard).aiUsage?.suggestionsUsed ?? 0;

    const result = await suggest(request, admin, first.id);
    test.skip(result.recommendedAssigneeId === null, 'Nobody else can take this request right now.');
    const current = await getRequest(request, admin, first.id);
    const assigned = await request.post(`${apiUrl}/api/requests/${first.id}/assign`, {
      headers: admin,
      data: { assigneeId: result.recommendedAssigneeId, rowVersion: current.rowVersion, suggestionInteractionId: result.interactionId },
    });
    expect(assigned.status(), await assigned.text()).toBe(200);

    const second = await raiseAssigned(request, '10.106.57');
    const secondCurrent = await getRequest(request, admin, second.id);
    const secondResult = await suggest(request, admin, second.id);
    test.skip(secondResult.recommendedAssigneeId === null, 'Nobody else can take this request right now.');
    const ignored = await request.post(`${apiUrl}/api/requests/${second.id}/assign`, {
      headers: admin,
      data: { assigneeId: secondResult.recommendedAssigneeId, rowVersion: secondCurrent.rowVersion, suggestionInteractionId: 99999999 },
    });
    expect(ignored.status(), await ignored.text()).toBe(200);

    const after = await request.get(`${apiUrl}/api/admin/reports/dashboard`, { headers: admin });
    const usage = ((await after.json()) as Dashboard).aiUsage;
    expect(usage?.suggestionsEnabled).toBe(true);
    expect(usage!.suggestionsUsed).toBeGreaterThanOrEqual(usedBefore + 1);
    expect(usage!.suggestions).toBeGreaterThanOrEqual(usage!.suggestionsUsed);
  });

  test('refuses a suggestion id that is not a positive number', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.106.58');
    const admin = await asAdmin(request, '10.106.58.4');
    const current = await getRequest(request, admin, scenario.id);

    const response = await request.post(`${apiUrl}/api/requests/${scenario.id}/assign`, {
      headers: admin,
      data: { assigneeId: 1, rowVersion: current.rowVersion, suggestionInteractionId: 0 },
    });

    expect(response.status()).toBe(400);
  });
});
