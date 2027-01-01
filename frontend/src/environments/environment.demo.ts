import { DEMO_ACCOUNTS } from './demo-accounts';

// Production build for the demo and the tests (docker compose up): the sign-in page offers the seeded accounts.
export const environment = {
  production: true,
  apiBaseUrl: '',
  demoAccounts: DEMO_ACCOUNTS,
};
