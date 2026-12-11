import { APIRequestContext, expect } from '@playwright/test';
import { Credentials, apiUrl } from './env';

/**
 * Signs in through the API. Each test file passes its own fake client address, so the login rate limit
 * (which counts per client address) never mixes the attempts of different files.
 */
export async function loginAs(request: APIRequestContext, credentials: Credentials, clientIp: string): Promise<string> {
  const response = await request.post(`${apiUrl}/api/auth/login`, {
    data: credentials,
    headers: { 'X-Forwarded-For': clientIp },
  });
  expect(response.status(), `login as ${credentials.email}`).toBe(200);

  const body = (await response.json()) as { accessToken: string };
  return body.accessToken;
}

export function bearer(token: string): Record<string, string> {
  return { Authorization: `Bearer ${token}` };
}