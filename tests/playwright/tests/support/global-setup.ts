import { request } from '@playwright/test';
import { apiUrl } from './env';

export default async function globalSetup(): Promise<void> {
  const context = await request.newContext();
  const response = await context.post(`${apiUrl}/api/test/reset`);
  if (!response.ok()) {
    throw new Error(
      `Test reset failed with status ${response.status()}. Is the stack running with Features__TestEndpoints=true?`,
    );
  }

  await context.dispose();
}