import { Role } from '../core/auth/auth.models';
import { IconName } from '../shared/ui/icon-names';

export interface NavItem {
  label: string;
  path: string;
  testId: string;
  icon?: IconName;
  /** A count shown beside the label, for example the requests waiting for a decision. */
  badge?: number;
  /** Other paths that belong to this link, so it stays highlighted on them (the tabs of System Management). */
  alsoActiveFor?: string[];
}

/** The top navigation of each role. A link is added here when its screen exists. */
export const NAV_ITEMS: Record<Role, NavItem[]> = {
  Requester: [
    { label: 'My Requests', path: '/my-requests', testId: 'nav-my-requests-link' },
    { label: 'Raise a Request', path: '/requests/new', testId: 'nav-raise-request-link' },
  ],
  Assignee: [{ label: 'Assigned Requests', path: '/assigned', testId: 'nav-assigned-requests-link' }],
  Admin: [
    { label: 'Dashboard', path: '/dashboard', testId: 'nav-dashboard-link' },
    { label: 'All Requests', path: '/admin/requests', testId: 'nav-all-requests-link' },
    { label: 'Assignee Routing', path: '/admin/routing', testId: 'nav-assignee-routing-link' },
    { label: 'System', path: '/admin/users', testId: 'nav-users-link', alsoActiveFor: ['/admin/sub-categories', '/admin/audit', '/admin/sign-ins'] },
  ],
};

/** The link to the approvals a person decides, shown only to people who decide any (managers and Admins). */
export const APPROVALS_NAV_ITEM: NavItem = { label: 'Pending Approvals', path: '/approvals', testId: 'nav-pending-approvals-link' };
