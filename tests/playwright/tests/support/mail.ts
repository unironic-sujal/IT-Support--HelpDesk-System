import { APIRequestContext, expect } from '@playwright/test';

/** The test mail server (smtp4dev). Every email the app sends lands here. */
export const mailUrl = process.env['MAIL_API_URL'] ?? 'http://localhost:5100';

export interface MailSummary {
  id: string;
  to: string[];
  subject: string;
}

export async function clearInbox(request: APIRequestContext): Promise<void> {
  await request.delete(`${mailUrl}/api/messages/*`);
}

async function list(request: APIRequestContext): Promise<MailSummary[]> {
  const response = await request.get(`${mailUrl}/api/messages?pageSize=200`);
  expect(response.status()).toBe(200);
  return ((await response.json()) as { results: MailSummary[] }).results;
}

/**
 * Waits for the emails to arrive (they are sent in the background) and returns the ones sent to this address whose
 * subject names the reference. Passes once at least `count` matching emails are there.
 */
export async function waitForMail(
  request: APIRequestContext,
  to: string,
  reference: string,
  count = 1,
): Promise<MailSummary[]> {
  let found: MailSummary[] = [];
  await expect
    .poll(
      async () => {
        found = (await list(request)).filter((mail) => mail.to.includes(to) && mail.subject.includes(`[${reference}]`));
        return found.length;
      },
      { message: `emails to ${to} about ${reference}`, timeout: 15_000 },
    )
    .toBeGreaterThanOrEqual(count);
  return found;
}

export async function mailsTo(request: APIRequestContext, to: string, reference: string): Promise<MailSummary[]> {
  return (await list(request)).filter((mail) => mail.to.includes(to) && mail.subject.includes(`[${reference}]`));
}

export async function bodyOf(request: APIRequestContext, mail: MailSummary): Promise<string> {
  const response = await request.get(`${mailUrl}/api/messages/${mail.id}/html`);
  expect(response.status()).toBe(200);
  return response.text();
}
