import { DemoAccount } from './demo-accounts';

// Production build. The API is on the same origin: nginx forwards /api and /health to the API container.
export const environment = {
  production: true,
  apiBaseUrl: '',
  // The demo stack fills this in with environment.demo.ts.
  demoAccounts: [] as DemoAccount[],
};
