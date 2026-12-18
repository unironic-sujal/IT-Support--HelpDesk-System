import { Page } from '@playwright/test';
import { Credentials, apiUrl } from './env';

/** Signs in through the API and hands the session to the page, as the Angular app would keep it. */
export async function signInAs(
  page: Page,
  credentials: Credentials,
  clientIp: string,
  accessTokenOverride?: string,
): Promise<void> {
  const response = await page.request.post(`${apiUrl}/api/auth/login`, {
    data: credentials,
    headers: { 'X-Forwarded-For': clientIp },
  });
  const session = (await response.json()) as { accessToken: string };
  const value = JSON.stringify(accessTokenOverride ? { ...session, accessToken: accessTokenOverride } : session);

  await page.addInitScript((stored) => sessionStorage.setItem('helpdesk.session', stored), value);
}

/**
 * Sends the sign-in, choose-a-password, forgot-password and reset-password calls that the page makes straight to the API, under a
 * client address of this test's own. Through the web server every page shares one client address, and sign-in and choosing a password
 * count against the same limit of 10 a minute (asking for and using a reset link have 5 a minute of their own), so a few tests that
 * use them would use up the room the other tests need to sign in through the page.
 */
export async function useOwnClientAddress(page: Page, clientIp: string): Promise<void> {
  await page.route(/\/api\/auth\/(login|change-password|forgot-password|reset-password)$/, async (route) => {
    const request = route.request();
    const headers: Record<string, string> = { ...request.headers(), 'x-forwarded-for': clientIp };
    delete headers['host'];

    const response = await route.fetch({ url: `${apiUrl}${new URL(request.url()).pathname}`, headers });
    await route.fulfill({ response });
  });
}