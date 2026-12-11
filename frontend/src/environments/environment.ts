// Production build. The API is on the same origin: nginx forwards /api and /health to the API container.
export const environment = {
  production: true,
  apiBaseUrl: '',
  // Shows the seeded demo accounts on the sign-in page. Set to false for a real deployment.
  showDemoAccounts: true,
};
