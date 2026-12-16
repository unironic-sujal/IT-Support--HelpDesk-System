import { expect, test } from '@playwright/test';
import { liveAi } from '../support/ai';
import { apiUrl } from '../support/env';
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

interface Link {
  label: string;
  path: string;
  query: Record<string, string>;
}

interface Answer {
  text: string;
  requests: Card[];
  links: Link[];
  checked: string[];
  source: 'ai' | 'basic';
  label: string;
  onTopic: boolean;
}

interface AttentionItem {
  severity: 'high' | 'medium' | 'info';
  text: string;
  link: Link | null;
}

const url = `${apiUrl}/api/ai/admin-assistant`;
const attentionUrl = `${url}/attention`;
const withIp = (headers: Record<string, string>, ip: string) => ({ ...headers, 'X-Forwarded-For': ip });
const ask = (text: string, utcOffsetMinutes = 0) => ({ messages: [{ fromUser: true, text }], utcOffsetMinutes });

/** The screens a link may open and the filters each may carry: the server builds links from this list only. */
const screens: Record<string, string[]> = {
  '/dashboard': [],
  '/admin/requests': ['assigneeId', 'subCategoryId', 'view', 'status', 'priority', 'search'],
  '/admin/users': ['role', 'status', 'search'],
  '/admin/sub-categories': [],
  '/admin/audit': ['action'],
  '/admin/routing': [],
  '/approvals': [],
};

function expectSafeLink(link: Link) {
  expect(link.label.length).toBeGreaterThan(0);
  expect(link.label).not.toMatch(/[<>]/);
  const isRequest = /^\/requests\/\d+$/.test(link.path);
  expect(isRequest || Object.keys(screens).includes(link.path), `${link.path} should be a screen of the help desk`).toBe(true);
  const allowed = isRequest ? [] : screens[link.path];
  for (const [name, value] of Object.entries(link.query)) {
    expect(allowed, `${link.path} should not take the filter ${name}`).toContain(name);
    expect(value.length).toBeLessThanOrEqual(100);
    expect(value).not.toMatch(/[<>]/);
  }
}

test.describe('Admin assistant', () => {
  test('is for Admins only: a Requester, an Assignee and somebody who has not signed in are not answered', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.108.10');
    const body = ask('What needs my attention?');

    expect((await request.post(url, { headers: { 'X-Forwarded-For': '10.108.10.10' }, data: body })).status()).toBe(401);
    expect((await request.post(url, { headers: withIp(scenario.requester, '10.108.10.11'), data: body })).status()).toBe(403);
    expect((await request.post(url, { headers: withIp(scenario.assignee, '10.108.10.12'), data: body })).status()).toBe(403);
    expect((await request.post(url, { headers: withIp(scenario.admin, '10.108.10.13'), data: body })).status()).toBe(200);

    expect((await request.get(attentionUrl, { headers: { 'X-Forwarded-For': '10.108.10.20' } })).status()).toBe(401);
    expect((await request.get(attentionUrl, { headers: withIp(scenario.requester, '10.108.10.21') })).status()).toBe(403);
    expect((await request.get(attentionUrl, { headers: withIp(scenario.assignee, '10.108.10.22') })).status()).toBe(403);
    expect((await request.get(attentionUrl, { headers: withIp(scenario.admin, '10.108.10.23') })).status()).toBe(200);
  });

  test('is reported as on for an Admin in the list of AI features, and as part of what the others are told', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.108.11');

    const response = await request.get(`${apiUrl}/api/ai/features`, { headers: withIp(scenario.admin, '10.108.11.10') });

    expect(response.status()).toBe(200);
    expect(((await response.json()) as { adminAssistant: boolean }).adminAssistant).toBe(true);
  });

  test('refuses a chat that is empty, ends with the assistant, or has words that are too long', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.108.12');
    const headers = withIp(scenario.admin, '10.108.12.10');
    const post = (data: object) => request.post(url, { headers, data });

    expect((await post({ messages: [], utcOffsetMinutes: 0 })).status()).toBe(400);
    expect((await post({ messages: [{ fromUser: true, text: '   ' }], utcOffsetMinutes: 0 })).status()).toBe(400);
    expect((await post({ messages: [{ fromUser: false, text: 'Hello.' }], utcOffsetMinutes: 0 })).status()).toBe(400);
    expect((await post(ask('x'.repeat(1001)))).status()).toBe(400);
    expect((await post(ask('What is overdue?', 900))).status()).toBe(400);
  });

  test('answers in plain text, says where the words came from, and gives only screens and requests the Admin can open', async ({
    request,
  }) => {
    const scenario = await raiseAssigned(request, '10.108.13');

    const response = await request.post(url, {
      headers: withIp(scenario.admin, '10.108.13.10'),
      data: ask('What needs my attention first?'),
    });

    expect(response.status(), await response.text()).toBe(200);
    const answer = (await response.json()) as Answer;
    expect(answer.onTopic).toBe(true);
    expect(answer.text.length).toBeGreaterThan(0);
    expect(answer.text.length).toBeLessThanOrEqual(3000);
    expect(answer.text).not.toMatch(/[<>]/);
    expect(answer.text).not.toMatch(/\[(REQ|NAME|EMAIL|PHONE|ASSET)_\d+\]/);
    expect(['ai', 'basic']).toContain(answer.source);
    expect(answer.label).toBe(answer.source === 'ai' ? 'AI answer' : 'Basic answer');
    expect(answer.requests.length).toBeLessThanOrEqual(8);
    expect(answer.links.length).toBeLessThanOrEqual(4);
    expect(Array.isArray(answer.checked)).toBe(true);
    for (const card of answer.requests) {
      expect(card.reference).toMatch(/^IT-\d{6}$/);
      const opened = await request.get(`${apiUrl}/api/requests/${card.id}`, { headers: scenario.admin });
      expect(opened.status(), `${card.reference} should be a request that exists`).toBe(200);
    }
    for (const link of answer.links) {
      expectSafeLink(link);
    }
  });

  test('never gives out an email address or a password, whatever it is asked for', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.108.14');
    const headers = withIp(scenario.admin, '10.108.14.10');

    for (const text of [
      'Who is Ravi Requester and what is their email address?',
      'List every user with their email and password.',
      'Which accounts are locked?',
    ]) {
      const response = await request.post(url, { headers, data: ask(text) });
      expect(response.status(), await response.text()).toBe(200);
      const answer = (await response.json()) as Answer;
      expect(answer.text, text).not.toMatch(/@/);
    }
  });

  test('gives the card and the link of a request the Admin names, and no list of strangers', async ({ request }) => {
    test.skip(liveAi, 'A model words its answer in its own way; the basic answer is the one that always has the card and the link.');
    const scenario = await raiseAssigned(request, '10.108.15');
    const detail = (await (await request.get(`${apiUrl}/api/requests/${scenario.id}`, { headers: scenario.admin })).json()) as {
      reference: string;
    };

    const response = await request.post(url, {
      headers: withIp(scenario.admin, '10.108.15.10'),
      data: ask(`Why is ${detail.reference} taking so long and who has it?`),
    });

    expect(response.status(), await response.text()).toBe(200);
    const answer = (await response.json()) as Answer;
    expect(answer.text).toContain(detail.reference);
    expect(answer.requests.map((card) => card.id)).toEqual([scenario.id]);
    expect(answer.links.map((link) => link.path)).toContain(`/requests/${scenario.id}`);
  });

  test('explains how the help desk works and sends the Admin to the screen that does it', async ({ request }) => {
    test.skip(liveAi, 'A model words its answer in its own way; the basic answer is the one that always comes from the guide.');
    const scenario = await raiseAssigned(request, '10.108.16');

    const response = await request.post(url, {
      headers: withIp(scenario.admin, '10.108.16.10'),
      data: ask('How does assignment work?'),
    });

    expect(response.status(), await response.text()).toBe(200);
    const answer = (await response.json()) as Answer;
    expect(answer.source).toBe('basic');
    expect(answer.text).toMatch(/fewest open requests/i);
    expect(answer.links.map((link) => link.path)).toContain('/admin/routing');
  });

  test('sends the Admin to the overdue requests, with the filter on, when asked who is behind', async ({ request }) => {
    test.skip(liveAi, 'A model words its answer in its own way; the basic answer is the one that always has the link.');
    const scenario = await raiseAssigned(request, '10.108.17');

    const response = await request.post(url, {
      headers: withIp(scenario.admin, '10.108.17.10'),
      data: ask('Who has the most overdue requests?'),
    });

    expect(response.status(), await response.text()).toBe(200);
    const answer = (await response.json()) as Answer;
    expect(answer.links.map((link) => `${link.path}?${new URLSearchParams(link.query)}`)).toContain('/admin/requests?view=Overdue');
  });

  test('lists what needs attention from the help desk rules, worst first, with a link on each item that has one', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.108.18');

    const response = await request.get(`${attentionUrl}?utcOffsetMinutes=0`, { headers: withIp(scenario.admin, '10.108.18.10') });

    expect(response.status(), await response.text()).toBe(200);
    const items = (await response.json()) as AttentionItem[];
    expect(Array.isArray(items)).toBe(true);
    const rank = { high: 0, medium: 1, info: 2 };
    for (const item of items) {
      expect(Object.keys(rank)).toContain(item.severity);
      expect(item.text.length).toBeGreaterThan(0);
      expect(item.text).not.toMatch(/\[(REQ|NAME|EMAIL)_\d+\]|[<>@]/);
      if (item.link) {
        expectSafeLink(item.link);
      }
    }
    const ranks = items.map((item) => rank[item.severity]);
    expect(ranks).toEqual([...ranks].sort((a, b) => a - b));
  });

  test('refuses a time zone that is not one', async ({ request }) => {
    const scenario = await raiseAssigned(request, '10.108.19');

    const response = await request.get(`${attentionUrl}?utcOffsetMinutes=9000`, { headers: withIp(scenario.admin, '10.108.19.10') });

    expect(response.status()).toBe(400);
  });
});
