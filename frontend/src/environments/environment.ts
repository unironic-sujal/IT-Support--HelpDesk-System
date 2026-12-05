// Production build. The API is on the same origin: nginx forwards /api and /health to the API container.
export const environment = {
  production: true,
  apiBaseUrl: '',
};