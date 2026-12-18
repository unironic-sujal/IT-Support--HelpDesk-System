/** The audit log: what Admins changed on accounts and on the catalogue. */

export type AuditArea = '' | 'users' | 'catalog';

export interface AuditLogEntry {
  id: number;
  action: string;
  area: 'Users' | 'Catalog';
  actorName: string | null;
  targetName: string | null;
  subject: string | null;
  detail: string | null;
  createdAt: string;
}

export interface AuditFilters {
  page: number;
  pageSize: number;
  area: AuditArea;
  action: string;
  /** A day, yyyy-MM-dd, or empty. */
  from: string;
  to: string;
  search: string;
}

export const DEFAULT_AUDIT_FILTERS: AuditFilters = { page: 1, pageSize: 25, area: '', action: '', from: '', to: '', search: '' };

/** Plain words for the action codes the API writes. An unknown code is shown as it is. */
export const AUDIT_ACTION_LABELS: Record<string, string> = {
  UserCreated: 'Account created',
  UserUpdated: 'Details changed',
  UserDeactivated: 'Account deactivated',
  UserReactivated: 'Account reactivated',
  UserUnlocked: 'Account unlocked',
  PasswordSet: 'Temporary password set',
  PasswordChanged: 'Password changed by the person',
  PasswordReset: 'Password reset by email',
  SubCategoryCreated: 'Sub-category added',
  SubCategoryUpdated: 'Sub-category changed',
  SubCategoryDeactivated: 'Sub-category deactivated',
  SubCategoryReactivated: 'Sub-category activated',
  SubCategoryDeleted: 'Sub-category deleted',
  CategoryUpdated: 'Category changed',
  CategoryDeactivated: 'Category deactivated',
  CategoryReactivated: 'Category activated',
};

export const AUDIT_ACTIONS = Object.entries(AUDIT_ACTION_LABELS).map(([code, label]) => ({ code, label }));

export function auditActionLabel(code: string): string {
  return AUDIT_ACTION_LABELS[code] ?? code;
}

/** What the line was done to: the person, or the kind of catalogue item. */
export function auditTarget(entry: AuditLogEntry): string | null {
  if (entry.targetName) {
    return entry.targetName;
  }

  return entry.subject === 'SubCategory' ? 'Sub-category' : entry.subject;
}

export function hasAuditFilters(filters: AuditFilters): boolean {
  return filters.area !== '' || filters.action !== '' || filters.from !== '' || filters.to !== '' || filters.search.trim() !== '';
}
