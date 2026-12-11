export const apiUrl = process.env['API_URL'] ?? 'http://localhost:5080';

export interface Credentials {
  email: string;
  password: string;
}

function required(name: string): string {
  const value = process.env[name];
  if (!value) {
    throw new Error(`${name} is not set. Add it to the .env file in the repo root (see .env.example).`);
  }

  return value;
}

export const users = {
  admin: { email: 'admin@helpdesk.local', password: required('SEED_ADMIN_PASSWORD') },
  requester: { email: 'ravi.requester@helpdesk.local', password: required('SEED_REQUESTER_PASSWORD') },
  otherRequester: { email: 'priya.requester@helpdesk.local', password: required('SEED_REQUESTER_PASSWORD') },
  assignee: { email: 'sam.assignee@helpdesk.local', password: required('SEED_ASSIGNEE_PASSWORD') },
  lockUser: { email: 'lock.user@helpdesk.local', password: required('SEED_REQUESTER_PASSWORD') },
} satisfies Record<string, Credentials>;