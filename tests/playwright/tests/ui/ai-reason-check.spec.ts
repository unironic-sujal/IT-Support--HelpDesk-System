import { APIRequestContext, Page, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { SubCategory } from '../support/data';
import { liveAi, skipModelAnswers, skipModelReason } from '../support/ai';
import { apiUrl, users } from '../support/env';
import { signInAs } from '../support/session';

const longReason =
  'We are moving the billing system to a new data centre. I will test the nightly jobs from home over the weekend. I need the VPN to reach the staging network.';

function isoDate(daysFromToday: number): string {
  const date = new Date();
  date.setUTCDate(date.getUTCDate() + daysFromToday);
  return date.toISOString().slice(0, 10);
}

async function openVpnForm(page: Page, ip: string, title: string) {
  await signInAs(page, users.requester, ip);
  await page.goto('/requests/new?mode=form');
  await page.getByTestId('new-request-subcategory-select').selectOption({ label: 'VPN Access' });
  await page.getByTestId('new-request-title-input').fill(title);
  await page.getByTestId('new-request-description-input').fill('I need to work from the client site next quarter.');
  await page.getByTestId('new-request-vpn-start-input').fill(isoDate(7));
}

async function raiseVpn(request: APIRequestContext, ip: string, vpnReason: string) {
  const headers = bearer(await loginAs(request, users.requester, ip));
  const title = `AI summary screen ${Date.now()}-${Math.floor(Math.random() * 1000)}`;
  const response = await request.post(`${apiUrl}/api/requests`, {
    headers,
    data: {
      title,
      description: 'I need to work from the client site next quarter.',
      subCategoryId: SubCategory.Vpn,
      vpnStartDate: isoDate(7),
      vpnDurationMonths: 3,
      vpnReason,
    },
  });
  expect(response.status()).toBe(201);
  return { id: ((await response.json()) as { id: number }).id, title };
}

test.describe('Check my reason (US-11.3)', () => {
  test('is off until there is a reason, then says the reason is clear and labels it an AI suggestion', async ({ page }) => {
    test.skip(skipModelAnswers, skipModelReason);
    await openVpnForm(page, '10.104.10.1', 'VPN for the billing migration');
    const button = page.getByTestId('new-request-reason-check-btn');

    await expect(button).toBeDisabled();
    await page.getByTestId('new-request-vpn-reason-input').fill(longReason);
    await expect(button).toBeEnabled();
    await button.click();

    await expect(page.getByTestId('new-request-reason-check-verdict-text')).toContainText('Your reason looks clear');
    await expect(page.getByTestId('new-request-reason-check-label-text')).toHaveText('AI suggestion');
    await expect(page.getByTestId('new-request-reason-check-tip-text')).not.toBeEmpty();
    if (!liveAi) {
      await expect(page.getByTestId('new-request-reason-check-tip-text')).toHaveText('The reason looks clear.');
    }
    await expect(page.getByTestId('new-request-reason-check-submit-text')).toHaveCount(0);

    // Editing the reason makes the advice stale, so it goes away.
    await page.getByTestId('new-request-vpn-reason-input').fill(`${longReason} Thanks.`);
    await expect(page.getByTestId('new-request-reason-check-result')).toHaveCount(0);
  });

  test('a vague reason gets a tip, and the request can still be submitted', async ({ page }) => {
    test.skip(skipModelAnswers, skipModelReason);
    const title = `VPN vague reason ${Date.now()}`;
    await openVpnForm(page, '10.104.10.2', title);
    await page.getByTestId('new-request-vpn-reason-input').fill('need vpn for work');
    await page.getByTestId('new-request-reason-check-btn').click();

    await expect(page.getByTestId('new-request-reason-check-verdict-text')).toContainText('could be clearer');
    await expect(page.getByTestId('new-request-reason-check-tip-text')).not.toBeEmpty();
    if (!liveAi) {
      await expect(page.getByTestId('new-request-reason-check-tip-text')).toContainText('Add more detail');
    }
    await expect(page.getByTestId('new-request-reason-check-submit-text')).toContainText('You can still submit');

    // The fixed rule (10 to 500 characters) is met, so the code lets it through.
    await page.getByTestId('new-request-submit-btn').click();
    await expect(page).toHaveURL(/\/requests\/\d+$/);
    await expect(page.getByTestId('request-detail-title-text')).toHaveText(title);
  });

  test('the fixed rules still hold: a reason under 10 characters is refused even if the check was run', async ({ page }) => {
    test.skip(skipModelAnswers, skipModelReason);
    await openVpnForm(page, '10.104.10.3', 'VPN with a very short reason');
    await page.getByTestId('new-request-vpn-reason-input').fill('vpn');
    await page.getByTestId('new-request-reason-check-btn').click();
    await expect(page.getByTestId('new-request-reason-check-verdict-text')).toContainText('could be clearer');

    await page.getByTestId('new-request-submit-btn').click();
    await expect(page).toHaveURL(/\/requests\/new/);
    await expect(page.getByText("Reason is too short.")).toBeVisible();
  });

  test('the check is not offered on a request that has no VPN reason', async ({ page }) => {
    await signInAs(page, users.requester, '10.104.10.4');
    await page.goto('/requests/new?mode=form');
    await page.getByTestId('new-request-subcategory-select').selectOption({ label: 'Hardware' });

    await expect(page.getByTestId('new-request-reason-check-btn')).toHaveCount(0);
  });
});

test.describe('AI summary on the approval screens (US-11.2)', () => {
  test('the manager sees the summary labelled as AI-generated, with the original reason shown next to it', async ({ page, request }) => {
    test.skip(skipModelAnswers, skipModelReason);
    const vpn = await raiseVpn(request, '10.104.11.1', longReason);

    await signInAs(page, users.manager, '10.104.11.2');
    await page.goto('/approvals');
    const card = page.getByTestId('approval-card').filter({ hasText: vpn.title });

    await expect(card.getByText('AI-generated summary')).toBeVisible();
    await expect(card.getByTestId('approval-card-ai-summary-text')).not.toBeEmpty();
    if (!liveAi) {
      await expect(card.getByTestId('approval-card-ai-summary-text')).toContainText('We are moving the billing system to a new data centre');
    }
    await expect(card.getByTestId('approval-card-justification-text')).toContainText('I need the VPN to reach the staging network.');
  });

  test('the request page shows the summary with its label to the people who can see the approval', async ({ page, request }) => {
    test.skip(skipModelAnswers, skipModelReason);
    const vpn = await raiseVpn(request, '10.104.11.3', longReason);

    await signInAs(page, users.requester, '10.104.11.4');
    await page.goto(`/requests/${vpn.id}`);

    await expect(page.getByTestId('request-approval-ai-summary-text')).toContainText('AI-generated');
    await expect(page.getByTestId('request-approval-ai-summary-text')).not.toBeEmpty();
    await expect(page.getByTestId('request-detail-vpn-reason-text')).toContainText(longReason);
  });

  test('a one-line reason shows no summary box', async ({ page, request }) => {
    test.skip(liveAi, 'The rule-based provider leaves a reason that is already one line without a summary.');
    const vpn = await raiseVpn(request, '10.104.11.5', 'Quarterly audit that needs the finance share.');

    await signInAs(page, users.manager, '10.104.11.6');
    await page.goto('/approvals');
    const card = page.getByTestId('approval-card').filter({ hasText: vpn.title });

    await expect(card).toBeVisible();
    await expect(card.getByTestId('approval-card-ai-summary-text')).toHaveCount(0);
  });
});
