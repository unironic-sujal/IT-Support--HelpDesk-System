export interface DemoAccount {
  role: string;
  name: string;
  email: string;
  testId: string;
}

/** Seeded accounts the sign-in page offers in the demo and in development. They are not in a production build. */
export const DEMO_ACCOUNTS: DemoAccount[] = [
  { role: 'Requester', name: 'Ravi', email: 'ravi.requester@helpdesk.local', testId: 'login-demo-requester-btn' },
  { role: 'Assignee', name: 'Sam', email: 'sam.assignee@helpdesk.local', testId: 'login-demo-assignee-btn' },
  { role: 'Admin', name: 'Asha', email: 'admin@helpdesk.local', testId: 'login-demo-admin-btn' },
];
