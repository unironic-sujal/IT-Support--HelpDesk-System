import { DEMO_ACCOUNTS } from './demo-accounts';

// Development build (npm start). Same origin: proxy.conf.json forwards /api and /health to http://localhost:5080.
export const environment = {
  production: false,
  apiBaseUrl: '',
  demoAccounts: DEMO_ACCOUNTS,
};
