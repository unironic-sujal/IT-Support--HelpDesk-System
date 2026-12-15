import { expect, test } from "@playwright/test";
import { skipModelAnswers, skipModelReason } from "../support/ai";
import { assigneeCredentials, users } from "../support/env";
import { signInAs } from "../support/session";
import { raiseAssigned } from "../support/workflow";

test.describe("Assignee assistant", () => {
  test("is offered to an Assignee only", async ({ page, request }) => {
    const scenario = await raiseAssigned(request, "10.107.20");

    await signInAs(page, users.requester, "10.107.20.11");
    await page.goto("/my-requests");
    await expect(page.getByTestId("app-title-text")).toBeVisible();
    await expect(page.getByTestId("assistant-launch-btn")).toHaveCount(0);

    const assignee = await page.context().newPage();
    await signInAs(
      assignee,
      assigneeCredentials(scenario.assigneeName),
      "10.107.20.12",
    );
    await assignee.goto("/assigned");
    await expect(assignee.getByTestId("assistant-launch-btn")).toBeVisible();
  });

  test("is not offered to an Admin", async ({ page }) => {
    await signInAs(page, users.admin, "10.107.21.1");
    await page.goto("/dashboard");

    await expect(page.getByTestId("app-title-text")).toBeVisible();
    await expect(page.getByTestId("assistant-launch-btn")).toHaveCount(0);
  });

  test("opens on a greeting and the quick questions, says what it can see, and closes with Escape or its button", async ({
    page,
    request,
  }) => {
    const scenario = await raiseAssigned(request, "10.107.22");
    await signInAs(
      page,
      assigneeCredentials(scenario.assigneeName),
      "10.107.22.9",
    );
    await page.goto("/assigned");

    await expect(page.getByTestId("assistant-panel")).toHaveCount(0);
    await page.getByTestId("assistant-launch-btn").click();

    await expect(page.getByTestId("assistant-panel")).toBeVisible();
    await expect(page.getByTestId("assistant-scope-text")).toContainText(
      "Reads only your own requests",
    );
    await expect(page.getByTestId("assistant-greeting")).toBeVisible();
    await expect(page.getByTestId("assistant-quick-btn")).toHaveCount(6);
    await expect(page.getByTestId("assistant-send-btn")).toBeDisabled();
    await expect(page.getByTestId("assistant-privacy-text")).toContainText(
      "hidden before your question reaches an AI model",
    );
    await expect(page.getByTestId("assistant-reset-btn")).toHaveCount(0);

    await page.keyboard.press("Escape");
    await expect(page.getByTestId("assistant-panel")).toHaveCount(0);

    await page.getByTestId("assistant-launch-btn").click();
    await expect(page.getByTestId("assistant-panel")).toBeVisible();
    await page.getByTestId("assistant-close-btn").click();
    await expect(page.getByTestId("assistant-panel")).toHaveCount(0);
  });

  test("answers a quick question and a typed one, labels each answer, and starts again on New chat", async ({
    page,
    request,
  }) => {
    const scenario = await raiseAssigned(request, "10.107.23");
    await signInAs(
      page,
      assigneeCredentials(scenario.assigneeName),
      "10.107.23.9",
    );
    await page.goto("/assigned");
    await page.getByTestId("assistant-launch-btn").click();

    await page.getByTestId("assistant-quick-btn").first().click();

    await expect(page.getByTestId("assistant-message")).toHaveCount(2);
    await expect(page.getByTestId("assistant-message").first()).toHaveAttribute(
      "data-role",
      "user",
    );
    await expect(page.getByTestId("assistant-message").nth(1)).toHaveAttribute(
      "data-role",
      "assistant",
    );
    await expect(
      page.getByTestId("assistant-message-text").nth(1),
    ).not.toBeEmpty();
    await expect(page.getByTestId("assistant-label-text")).toHaveText(
      /^(AI|Basic) answer$/,
    );
    await expect(page.getByTestId("assistant-quick-btn")).toHaveCount(0);

    await page
      .getByTestId("assistant-composer-input")
      .fill("How many requests are overdue?");
    await page.getByTestId("assistant-send-btn").click();
    await expect(page.getByTestId("assistant-message")).toHaveCount(4);
    await expect(page.getByTestId("assistant-composer-input")).toHaveValue("");
    await expect(page.getByTestId("assistant-thinking-text")).toHaveCount(0);

    await page.getByTestId("assistant-reset-btn").click();
    await expect(page.getByTestId("assistant-message")).toHaveCount(0);
    await expect(page.getByTestId("assistant-quick-btn")).toHaveCount(6);
  });

  test("shows the requests an answer is about as cards that open the request, and keeps the chat after leaving the page", async ({
    page,
    request,
  }) => {
    test.skip(skipModelAnswers, skipModelReason);
    const scenario = await raiseAssigned(request, "10.107.24");
    await signInAs(
      page,
      assigneeCredentials(scenario.assigneeName),
      "10.107.24.9",
    );
    await page.goto("/assigned");
    await page.getByTestId("assistant-launch-btn").click();
    await page.getByTestId("assistant-quick-btn").first().click();

    await expect(page.getByTestId("assistant-card").first()).toBeVisible();
    await expect(
      page.getByTestId("assistant-card-reference-text").first(),
    ).toHaveText(/^IT-\d{6}$/);
    const title = await page
      .getByTestId("assistant-card-title-text")
      .first()
      .innerText();

    await page.getByTestId("assistant-card").first().click();
    await expect(page).toHaveURL(/\/requests\/\d+$/);
    await expect(page.getByTestId("request-detail-title-text")).toHaveText(
      title,
    );

    // The chat is kept for the session, so it is still there on the next page.
    await expect(page.getByTestId("assistant-launch-btn")).toBeVisible();
    await page.getByTestId("assistant-launch-btn").click();
    await expect(page.getByTestId("assistant-message")).toHaveCount(2);
  });

  test("the chat is gone when the Assignee signs out", async ({
    page,
    request,
  }) => {
    const scenario = await raiseAssigned(request, "10.107.25");
    await signInAs(
      page,
      assigneeCredentials(scenario.assigneeName),
      "10.107.25.9",
    );
    await page.goto("/assigned");
    await page.getByTestId("assistant-launch-btn").click();
    await page.getByTestId("assistant-quick-btn").first().click();
    await expect(page.getByTestId("assistant-message")).toHaveCount(2);

    const kept = await page.evaluate(() =>
      Object.keys(sessionStorage).filter((key) =>
        key.startsWith("helpdesk.assistant."),
      ),
    );
    expect(kept.length).toBe(1);

    await page.getByTestId("app-logout-btn").click();
    await expect(page).toHaveURL(/\/login/);

    const left = await page.evaluate(() =>
      Object.keys(sessionStorage).filter((key) =>
        key.startsWith("helpdesk.assistant."),
      ),
    );
    expect(left).toEqual([]);
  });
});
