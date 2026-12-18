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

/** Waits for emails to this address whose subject contains the text, for mail that is not about a request. Passes once at least `count` are there. */
export async function waitForMailTo(request: APIRequestContext, to: string, subjectPart: string, count = 1): Promise<MailSummary[]> {
  let found: MailSummary[] = [];
  await expect
    .poll(
      async () => {
        found = await mailsWith(request, to, subjectPart);
        return found.length;
      },
      { message: `emails to ${to} with "${subjectPart}" in the subject`, timeout: 15_000 },
    )
    .toBeGreaterThanOrEqual(count);
  return found;
}

/** The emails to this address whose subject contains the text, as they are now. */
export async function mailsWith(request: APIRequestContext, to: string, subjectPart: string): Promise<MailSummary[]> {
  return (await list(request)).filter((mail) => mail.to.includes(to) && mail.subject.includes(subjectPart));
}

/** The token of a password reset link. It follows the # of the address, so only the page in the browser ever sees it. */
export function resetTokenIn(body: string): string {
  const token = /reset-password#token=([A-Za-z0-9_-]+)/.exec(body)?.[1];
  expect(token, 'a reset link in the email').toBeTruthy();
  return token as string;
}

export async function bodyOf(request: APIRequestContext, mail: MailSummary): Promise<string> {
  const response = await request.get(`${mailUrl}/api/messages/${mail.id}/html`);
  expect(response.status()).toBe(200);
  return response.text();
}
