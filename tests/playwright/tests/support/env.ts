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
  /** Handles every sub-category but is not available, so nothing is assigned to this one automatically. */
  unavailableAssignee: { email: 'lena.unavailable@helpdesk.local', password: required('SEED_ASSIGNEE_PASSWORD') },
  manager: { email: 'meera.manager@helpdesk.local', password: required('SEED_REQUESTER_PASSWORD') },
  noManager: { email: 'tara.nomanager@helpdesk.local', password: required('SEED_REQUESTER_PASSWORD') },
  lockUser: { email: 'lock.user@helpdesk.local', password: required('SEED_REQUESTER_PASSWORD') },
} satisfies Record<string, Credentials>;

export const assigneeNames = ['Sam Assignee', 'Neha Assignee', 'Omar Assignee'] as const;

/** The seed Assignee with this full name. Requests are assigned automatically, so a test looks the Assignee up by name. */
export function assigneeCredentials(fullName: string): Credentials {
  const first = fullName.split(' ')[0].toLowerCase();
  return { email: `${first}.assignee@helpdesk.local`, password: users.assignee.password };
}


/** The one answer to every sign-in that fails, whatever the reason. */
export const signInRefused =
  "We couldn't sign you in. Check your email and password. If you've tried several times, reset your password or contact IT support.";

/** Where the web app (nginx) is served. Its answers carry the page headers, and it forwards /api to the API. */
export const webUrl = process.env['BASE_URL'] ?? 'http://localhost:8080';
