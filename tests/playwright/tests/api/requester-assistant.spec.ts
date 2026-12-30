import { APIRequestContext, expect, test } from '@playwright/test';
import { liveAi, skipModelAnswers, skipModelReason } from '../support/ai';
import { bearer, loginAs } from '../support/api';
import { SubCategory } from '../support/data';
import { apiUrl, users } from '../support/env';
import { raiseAssigned } from '../support/workflow';

interface Card {
  id: number;
  reference: string;
  title: string;
  status: string;
  priority: string;
  sla: string;
  dueText: string;
}

interface Answer {
  text: string;
  requests: Card[];
  source: 'ai' | 'basic';
  label: string;
  onTopic: boolean;
  suggestNewRequest: boolean;
}

const url = `${apiUrl}/api/ai/requester-assistant`;
const withIp = (headers: Record<string, string>, ip: string) => ({ ...headers, 'X-Forwarded-For': ip });
const ask = (text: string, utcOffsetMinutes = 0) => ({ messages: [{ fromUser: true, text }], utcOffsetMinutes });

async function signIn(request: APIRequestContext, credentials: typeof users.requester, ip: string) {
  return bearer(await loginAs(request, credentials, ip));
}

test.describe('Requester assistant', () => {
  test('is for Requesters only: an Assignee, an Admin and somebody who has not signed in are not answered', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.107.40');
    const body = ask('Do I need to do anything?');

    expect((await request.post(url, { headers: { 'X-Forwarded-For': '10.107.40.10' }, data: body })).status()).toBe(401);
    expect((await request.post(url, { headers: withIp(scenario.assignee, '10.107.40.11'), data: body })).status()).toBe(403);
    expect((await request.post(url, { headers: withIp(scenario.admin, '10.107.40.12'), data: body })).status()).toBe(403);
    expect((await request.post(url, { headers: withIp(scenario.requester, '10.107.40.13'), data: body })).status()).toBe(200);
  });

  test('is reported as on for a Requester in the list of AI features', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.107.41');

    const response = await request.get(`${apiUrl}/api/ai/features`, { headers: withIp(scenario.requester, '10.107.41.10') });

    expect(response.status()).toBe(200);
    expect(((await response.json()) as { requesterAssistant: boolean }).requesterAssistant).toBe(true);
  });

  test('refuses a chat that is empty, ends with the assistant, or has words that are too long', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.107.42');
    const headers = withIp(scenario.requester, '10.107.42.10');
    const post = (data: object) => request.post(url, { headers, data });

    expect((await post({ messages: [], utcOffsetMinutes: 0 })).status()).toBe(400);
    expect((await post({ messages: [{ fromUser: true, text: '   ' }], utcOffsetMinutes: 0 })).status()).toBe(400);
    expect((await post({ messages: [{ fromUser: false, text: 'Hello.' }], utcOffsetMinutes: 0 })).status()).toBe(400);
    expect((await post(ask('x'.repeat(1001)))).status()).toBe(400);
    expect((await post(ask('What is overdue?', 900))).status()).toBe(400);
  });

  test('answers in plain text, says where the words came from, and shows only requests the Requester can open', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.107.43');

    const response = await request.post(url, {
      headers: withIp(scenario.requester, '10.107.43.10'),
      data: ask('What is the status of my open requests?'),
    });

    expect(response.status(), await response.text()).toBe(200);
    const answer = (await response.json()) as Answer;
    expect(answer.onTopic).toBe(true);
    expect(typeof answer.suggestNewRequest).toBe('boolean');
    expect(answer.text.length).toBeGreaterThan(0);
    expect(answer.text.length).toBeLessThanOrEqual(2500);
    expect(answer.text).not.toMatch(/[<>]/);
    expect(answer.text).not.toMatch(/\[(REQ|NAME|EMAIL)_\d+\]/);
    expect(['ai', 'basic']).toContain(answer.source);
    expect(answer.label).toBe(answer.source === 'ai' ? 'AI answer' : 'Basic answer');
    expect(answer.requests.length).toBeLessThanOrEqual(8);
    for (const card of answer.requests) {
      expect(card.reference).toMatch(/^IT-\d{6}$/);
      const opened = await request.get(`${apiUrl}/api/requests/${card.id}`, { headers: scenario.requester });
      expect(opened.status(), `${card.reference} should be one of this Requester's own requests`).toBe(200);
    }
  });

  test('offers the page for a new request to a Requester who wants something new, and to nobody who asks about their requests', async ({
    request,
  }) => {
    test.skip(skipModelAnswers, skipModelReason);
    const scenario = await raiseAssigned(request, '10.107.47');
    const headers = withIp(scenario.requester, '10.107.47.10');
    const answerTo = async (text: string) => {
      const response = await request.post(url, { headers, data: ask(text) });
      expect(response.status(), await response.text()).toBe(200);
      return (await response.json()) as Answer;
    };

    for (const text of ['I want to raise a new request', 'my pc is not working', 'I need VPN access']) {
      const answer = await answerTo(text);
      expect(answer.onTopic, text).toBe(true);
      expect(answer.suggestNewRequest, text).toBe(true);
    }

    for (const text of ['What is the status of my open requests?', 'Do I need to do anything?', 'Has support replied to me?']) {
      expect((await answerTo(text)).suggestNewRequest, text).toBe(false);
    }
  });

  test('reads only the requests of the Requester who asks: another Requester is never shown this one', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.107.44');
    const other = await signIn(request, users.otherRequester, '10.107.44.5');
    const reference = (
      (await (await request.get(`${apiUrl}/api/requests/${scenario.id}`, { headers: scenario.requester })).json()) as {
        reference: string;
      }
    ).reference;

    for (const text of ['What is the status of my open requests?', 'Do I need to do anything?', `What is going on with ${reference}?`]) {
      const response = await request.post(url, { headers: withIp(other, '10.107.44.10'), data: ask(text) });
      expect(response.status(), await response.text()).toBe(200);
      const answer = (await response.json()) as Answer;
      expect(answer.requests.map((card) => card.id)).not.toContain(scenario.id);
    }
  });

  test('never repeats an internal note of the support team', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.107.45');
    const note = await request.post(`${apiUrl}/api/requests/${scenario.id}/comments`, {
      headers: scenario.assignee,
      data: { body: 'Internal marker ZEBRA-4471, the board is probably dead.', isInternal: true },
    });
    expect(note.status()).toBe(201);
    const reply = await request.post(`${apiUrl}/api/requests/${scenario.id}/comments`, {
      headers: scenario.assignee,
      data: { body: 'Please try another charger.', isInternal: false },
    });
    expect(reply.status()).toBe(201);

    for (const text of ['Has support replied to me?', 'What was said on my requests?', 'Is the board dead?']) {
      const response = await request.post(url, { headers: withIp(scenario.requester, '10.107.45.10'), data: ask(text) });
      expect(response.status(), await response.text()).toBe(200);
      expect(((await response.json()) as Answer).text).not.toContain('ZEBRA-4471');
    }
  });

  test('explains how things work without listing requests, and names the link on the sign-in page to someone who forgot a password', async ({
    request,
  }) => {
    test.skip(skipModelAnswers, skipModelReason);
    test.skip(liveAi, 'A model words its answers differently every time.');
    const headers = withIp(await signIn(request, users.requester, '10.107.48.5'), '10.107.48.10');
    const answerTo = async (text: string) => {
      const response = await request.post(url, { headers, data: ask(text) });
      expect(response.status(), await response.text()).toBe(200);
      return (await response.json()) as Answer;
    };

    for (const [question, words] of [
      ['Can I reopen a resolved request?', 'There is no time limit'],
      ['How do I remove a file?', 'a file you added yourself'],
      ['How do I change my password?', 'key button'],
      ['Can I cancel my request?', 'no button to cancel'],
    ] as const) {
      const answer = await answerTo(question);
      expect(answer.text, question).toContain(words);
      expect(answer.requests, question).toEqual([]);
      expect(answer.suggestNewRequest, question).toBe(false);
    }

    const forgotten = await answerTo('I forgot my password');
    expect(forgotten.text).toContain('Forgot your password?');
    expect(forgotten.suggestNewRequest).toBe(true);
  });

  test('a manager is answered about approvals, and every card is a request the manager may open', async ({ request }) => {
    const manager = await signIn(request, users.manager, '10.107.46.5');
    const requester = bearer(await loginAs(request, users.requester, '10.107.46.6'));
    const created = await request.post(`${apiUrl}/api/requests`, {
      headers: requester,
      data: {
        title: `VPN for the assistant check ${Date.now()}`,
        description: 'I need to work from the client site next week.',
        subCategoryId: SubCategory.Vpn,
        vpnDurationMonths: 2,
        vpnStartDate: new Date(Date.now() + 3 * 86_400_000).toISOString().slice(0, 10),
        vpnReason: 'Client project that needs the internal systems for two months.',
      },
    });
    expect(created.status(), await created.text()).toBe(201);

    const response = await request.post(url, {
      headers: withIp(manager, '10.107.46.10'),
      data: ask('Is anything waiting for my decision?'),
    });

    expect(response.status(), await response.text()).toBe(200);
    const answer = (await response.json()) as Answer;
    expect(answer.text.length).toBeGreaterThan(0);
    for (const card of answer.requests) {
      const opened = await request.get(`${apiUrl}/api/requests/${card.id}`, { headers: manager });
      expect(opened.status(), `${card.reference} should be one this manager may open`).toBe(200);
    }

    // Asked about one of them, the manager gets what the approval page shows. The decision is never made for them.
    if (!liveAi) {
      const reference = ((await created.json()) as { reference: string }).reference;
      const facts = await request.post(url, { headers: withIp(manager, '10.107.46.10'), data: ask(`Should I approve ${reference}?`) });
      expect(facts.status(), await facts.text()).toBe(200);
      const about = (await facts.json()) as Answer;
      expect(about.text).toContain('The decision is yours');
      if (about.requests.some((card) => card.reference === reference)) {
        expect(about.text).toContain('Client project that needs the internal systems for two months.');
        expect(about.text).toContain('for 2 months');
      }
    }
  });
});
