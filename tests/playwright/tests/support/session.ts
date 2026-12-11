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