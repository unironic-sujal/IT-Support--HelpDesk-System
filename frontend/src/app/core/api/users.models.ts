import { Role } from '../auth/auth.models';

export type UserRole = Role;

export const USER_ROLES: UserRole[] = ['Requester', 'Assignee', 'Admin'];

/** A person as the Admin sees them. It never carries a password. */
export interface UserRecord {
  id: number;
  fullName: string;
  email: string;
  role: UserRole;
  department: string | null;
  isActive: boolean;
  isAvailable: boolean;
  reportingManagerId: number | null;
  reportingManagerName: string | null;
  isLocked: boolean;
  lockoutEnd: string | null;
  failedAttempts: number;
  maxFailedAttempts: number;
  /** Still has the first or temporary password an Admin chose. */
  mustChangePassword?: boolean;
  createdAt: string;
}

export interface UserSummary {
  total: number;
  active: number;
  inactive: number;
  locked: number;
  admins: number;
  assignees: number;
  requesters: number;
}

/** An active person who can be picked, such as a reporting manager. */
export interface UserOption {
  id: number;
  fullName: string;
  email: string;
  role: UserRole;
}

export type UserStatusFilter = '' | 'active' | 'inactive' | 'locked';

export interface UserFilters {
  page: number;
  pageSize: number;
  role: '' | UserRole;
  status: UserStatusFilter;
  search: string;
}

export const DEFAULT_USER_FILTERS: UserFilters = { page: 1, pageSize: 10, role: '', status: '', search: '' };

export interface CreateUserPayload {
  fullName: string;
  email: string;
  role: UserRole;
  department: string | null;
  reportingManagerId: number | null;
  password: string;
  isActive: boolean;
}

export interface UpdateUserPayload {
  fullName: string;
  email: string;
  role: UserRole;
  department: string | null;
  reportingManagerId: number | null;
  isActive: boolean;
}

export interface AuditEntry {
  id: number;
  action: string;
  actorName: string | null;
  detail: string | null;
  createdAt: string;
}
