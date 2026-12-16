import { ParamMap } from '@angular/router';
import {
  AUDIT_ACTIONS,
  AuditArea,
  AuditFilters,
  DEFAULT_AUDIT_FILTERS,
} from '../../core/api/audit.models';

const AREAS: AuditArea[] = ['users', 'catalog'];
const DATE = /^\d{4}-\d{2}-\d{2}$/;

/**
 * Reads the audit log filters from the URL: the area, the action, the dates and the search. Anything unknown falls back to "all", so a
 * bad link never breaks the page. The page and its size are not in the URL: a link always starts on the first page.
 */
export function auditFiltersFromParams(
  params: ParamMap,
  current: AuditFilters = DEFAULT_AUDIT_FILTERS,
): AuditFilters {
  const area = params.get('area');
  const action = params.get('action');
  const from = params.get('from');
  const to = params.get('to');

  return {
    page: 1,
    pageSize: current.pageSize,
    area: AREAS.includes(area as AuditArea) ? (area as AuditArea) : '',
    action: AUDIT_ACTIONS.some(({ code }) => code === action) ? (action as string) : '',
    from: from !== null && DATE.test(from) ? from : '',
    to: to !== null && DATE.test(to) ? to : '',
    search: (params.get('search') ?? '').slice(0, 100),
  };
}

/** Only what narrows the log goes into the URL. */
export function auditParamsFromFilters(filters: AuditFilters): Record<string, string | null> {
  return {
    area: filters.area || null,
    action: filters.action || null,
    from: filters.from || null,
    to: filters.to || null,
    search: filters.search.trim() || null,
  };
}

/** True when two sets of filters show the same log, whatever page they are on. */
export function sameAuditFilters(a: AuditFilters, b: AuditFilters): boolean {
  return JSON.stringify(auditParamsFromFilters(a)) === JSON.stringify(auditParamsFromFilters(b));
}
