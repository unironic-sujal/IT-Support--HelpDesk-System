import { request } from '@playwright/test';
import { apiUrl } from './env';
import { clearInbox } from './mail';

export default async function globalSetup(): Promise<void> {
  const context = await request.newContext();
  const response = await context.post(`${apiUrl}/api/test/reset`);
  if (!response.ok()) {
    throw new Error(
      `Test reset failed with status ${response.status()}. Is the stack running with Features__TestEndpoints=true?`,
    );
  }

  // References restart at IT-000001 after a reset, so old emails would match new requests.
  await clearInbox(context).catch(() => undefined);

  await context.dispose();
}