import { APIRequestContext, expect, test } from "@playwright/test";
import { bearer, loginAs } from "../support/api";
import { apiUrl, assigneeCredentials, assigneeNames } from "../support/env";
import { Scenario, raiseAssigned } from "../support/workflow";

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
  source: "ai" | "basic";
  label: string;
  onTopic: boolean;
}

const url = `${apiUrl}/api/ai/assistant`;
const withIp = (headers: Record<string, string>, ip: string) => ({
  ...headers,
  "X-Forwarded-For": ip,
});
const ask = (text: string, utcOffsetMinutes = 0) => ({
  messages: [{ fromUser: true, text }],
  utcOffsetMinutes,
});

async function otherAssignee(
  request: APIRequestContext,
  scenario: Scenario,
  ip: string,
) {
  const name = assigneeNames.find(
    (candidate) => candidate !== scenario.assigneeName,
  )!;
  return bearer(await loginAs(request, assigneeCredentials(name), ip));
}

test.describe("Assignee assistant", () => {
  test("is for Assignees only: nobody else, and nobody who has not signed in, is answered", async ({
    request,
  }) => {
    const scenario = await raiseAssigned(request, "10.107.10");
    const body = ask("What needs my first attention?");

    expect(
      (
        await request.post(url, {
          headers: { "X-Forwarded-For": "10.107.10.10" },
          data: body,
        })
      ).status(),
    ).toBe(401);
    expect(
      (
        await request.post(url, {
          headers: withIp(scenario.requester, "10.107.10.11"),
          data: body,
        })
      ).status(),
    ).toBe(403);
    expect(
      (
        await request.post(url, {
          headers: withIp(scenario.admin, "10.107.10.12"),
          data: body,
        })
      ).status(),
    ).toBe(403);
    expect(
      (
        await request.post(url, {
          headers: withIp(scenario.assignee, "10.107.10.13"),
          data: body,
        })
      ).status(),
    ).toBe(200);
  });

  test("is reported as on for an Assignee in the list of AI features", async ({
    request,
  }) => {
    const scenario = await raiseAssigned(request, "10.107.11");

    const response = await request.get(`${apiUrl}/api/ai/features`, {
      headers: withIp(scenario.assignee, "10.107.11.10"),
    });

    expect(response.status()).toBe(200);
    expect(((await response.json()) as { assistant: boolean }).assistant).toBe(
      true,
    );
  });

  test("refuses a chat that is empty, ends with the assistant, or has words that are too long", async ({
    request,
  }) => {
    const scenario = await raiseAssigned(request, "10.107.12");
    const headers = withIp(scenario.assignee, "10.107.12.10");
    const post = (data: object) => request.post(url, { headers, data });

    expect((await post({ messages: [], utcOffsetMinutes: 0 })).status()).toBe(
      400,
    );
    expect(
      (
        await post({
          messages: [{ fromUser: true, text: "   " }],
          utcOffsetMinutes: 0,
        })
      ).status(),
    ).toBe(400);
    expect(
      (
        await post({
          messages: [{ fromUser: false, text: "Hello." }],
          utcOffsetMinutes: 0,
        })
      ).status(),
    ).toBe(400);
    expect((await post(ask("x".repeat(1001)))).status()).toBe(400);
    expect((await post(ask("What is overdue?", 900))).status()).toBe(400);
    expect(
      (
        await post({
          messages: Array.from({ length: 21 }, (_, index) => ({
            fromUser: index % 2 === 0,
            text: "Hello.",
          })),
          utcOffsetMinutes: 0,
        })
      ).status(),
    ).toBe(400);
  });

  test("answers in plain text, says where the words came from, and shows only requests the Assignee can open", async ({
    request,
  }) => {
    const scenario = await raiseAssigned(request, "10.107.13");

    const response = await request.post(url, {
      headers: withIp(scenario.assignee, "10.107.13.10"),
      data: ask("What needs my first attention?"),
    });

    expect(response.status(), await response.text()).toBe(200);
    const answer = (await response.json()) as Answer;
    expect(answer.onTopic).toBe(true);
    expect(answer.text.length).toBeGreaterThan(0);
    expect(answer.text.length).toBeLessThanOrEqual(2500);
    expect(answer.text).not.toMatch(/[<>]/);
    expect(answer.text).not.toMatch(/\[(REQ|NAME|EMAIL)_\d+\]/);
    expect(["ai", "basic"]).toContain(answer.source);
    expect(answer.label).toBe(
      answer.source === "ai" ? "AI answer" : "Basic answer",
    );
    expect(answer.requests.length).toBeLessThanOrEqual(8);
    for (const card of answer.requests) {
      expect(card.reference).toMatch(/^IT-\d{6}$/);
      const opened = await request.get(`${apiUrl}/api/requests/${card.id}`, {
        headers: scenario.assignee,
      });
      expect(
        opened.status(),
        `${card.reference} should be one of this Assignee's own requests`,
      ).toBe(200);
    }
  });

  test("reads only the queue of the Assignee who asks: another Assignee is never shown this request", async ({
    request,
  }) => {
    const scenario = await raiseAssigned(request, "10.107.14");
    const other = await otherAssignee(request, scenario, "10.107.14.5");

    for (const text of [
      "What needs my first attention?",
      "Which requests were assigned to me today?",
      "What is overdue or at risk?",
    ]) {
      const response = await request.post(url, {
        headers: withIp(other, "10.107.14.10"),
        data: ask(text),
      });
      expect(response.status(), await response.text()).toBe(200);
      const answer = (await response.json()) as Answer;
      expect(answer.requests.map((card) => card.id)).not.toContain(scenario.id);
    }
  });

  test("a chat that goes on is answered too, and a request someone else raised cannot be reached by typing its reference", async ({
    request,
  }) => {
    const scenario = await raiseAssigned(request, "10.107.15");
    const other = await otherAssignee(request, scenario, "10.107.15.5");
    const reference = (
      (await (
        await request.get(`${apiUrl}/api/requests/${scenario.id}`, {
          headers: scenario.assignee,
        })
      ).json()) as {
        reference: string;
      }
    ).reference;

    const turn = await request.post(url, {
      headers: withIp(other, "10.107.15.10"),
      data: {
        messages: [
          { fromUser: true, text: "What needs my first attention?" },
          { fromUser: false, text: "Nothing is urgent." },
          { fromUser: true, text: `And what is going on with ${reference}?` },
        ],
        utcOffsetMinutes: 330,
      },
    });

    expect(turn.status(), await turn.text()).toBe(200);
    const answer = (await turn.json()) as Answer;
    expect(answer.requests.map((card) => card.id)).not.toContain(scenario.id);
  });
});
