import { ParamMap } from '@angular/router';
import {
  DEFAULT_USER_FILTERS,
  USER_ROLES,
  UserFilters,
  UserRole,
  UserStatusFilter,
} from '../../core/api/users.models';

const STATUSES: UserStatusFilter[] = ['active', 'inactive', 'locked'];

/**
 * Reads the Users list filters from the URL: the role, the status and the search. Anything unknown falls back to "all", so a bad link
 * never breaks the page. The page and its size are not in the URL: a link always starts on the first page.
 */
export function userFiltersFromParams(
  params: ParamMap,
  current: UserFilters = DEFAULT_USER_FILTERS,
): UserFilters {
  const role = params.get('role');
  const status = params.get('status');

  return {
    page: 1,
    pageSize: current.pageSize,
    role: USER_ROLES.includes(role as UserRole) ? (role as UserRole) : '',
    status: STATUSES.includes(status as UserStatusFilter) ? (status as UserStatusFilter) : '',
    search: (params.get('search') ?? '').slice(0, 100),
  };
}

/** Only what narrows the list goes into the URL. */
export function userParamsFromFilters(filters: UserFilters): Record<string, string | null> {
  return {
    role: filters.role || null,
    status: filters.status || null,
    search: filters.search.trim() || null,
  };
}

/** True when two sets of filters show the same list, whatever page they are on. */
export function sameUserFilters(a: UserFilters, b: UserFilters): boolean {
  return JSON.stringify(userParamsFromFilters(a)) === JSON.stringify(userParamsFromFilters(b));
}
