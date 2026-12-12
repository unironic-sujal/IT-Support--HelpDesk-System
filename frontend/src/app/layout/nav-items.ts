import { Role } from '../core/auth/auth.models';
import { IconName } from '../shared/ui/icon-names';

export interface NavItem {
  label: string;
  path: string;
  testId: string;
  icon?: IconName;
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
  ],
};
