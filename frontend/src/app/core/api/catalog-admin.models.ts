import { FieldRule, Priority } from './requests.models';

/** The category as the Admin manages it (US-3.3). */
export interface CategoryRecord {
  id: number;
  name: string;
  description: string;
  isActive: boolean;
  subCategoryCount: number;
  activeSubCategoryCount: number;
  updatedAt: string | null;
}

export interface UpdateCategoryPayload {
  name: string;
  description: string;
  isActive: boolean;
}

/** A sub-category as the Admin sees it, active or not, with how many requests use it (US-3.2). */
export interface AdminSubCategory {
  id: number;
  name: string;
  description: string;
  defaultPriority: Priority;
  minimumPriority: Priority;
  slaTargetMinutes: number;
  requiresApproval: boolean;
  assetTagRule: FieldRule;
  deviceTypeRule: FieldRule;
  requiresTargetSystem: boolean;
  requiresVpnDetails: boolean;
  isOutage: boolean;
  isActive: boolean;
  sortOrder: number;
  requestCount: number;
  openRequestCount: number;
}

export interface SaveSubCategoryPayload {
  name: string;
  description: string;
  defaultPriority: Priority;
  minimumPriority: Priority;
  requiresApproval: boolean;
  assetTagRule: FieldRule;
  deviceTypeRule: FieldRule;
  requiresTargetSystem: boolean;
  requiresVpnDetails: boolean;
  isOutage: boolean;
  isActive: boolean;
}

/** What a delete did: removed for good, or deactivated because requests still use it (US-3.2 AC2). */
export interface DeleteSubCategoryResult {
  outcome: 'Deleted' | 'Deactivated';
  subCategory: AdminSubCategory | null;
}

export interface CatalogAuditEntry {
  id: number;
  action: string;
  actorName: string | null;
  subject: string | null;
  detail: string | null;
  createdAt: string;
}

/** Critical is never a default and never a minimum (the stories, section 3). */
export const SUB_CATEGORY_PRIORITIES: Priority[] = ['High', 'Medium', 'Low'];

export const FIELD_RULES: FieldRule[] = ['Hidden', 'Optional', 'Required'];

/** Smaller is more urgent, like the API. */
export const PRIORITY_RANK: Record<Priority, number> = { Critical: 1, High: 2, Medium: 3, Low: 4 };

export type SubCategoryStatusFilter = '' | 'active' | 'inactive';

/** "Asset tag (Req), Device type (Opt)" for the table. The VPN fields are the three the request form asks for. */
export function fieldRuleSummary(item: Pick<AdminSubCategory, 'assetTagRule' | 'deviceTypeRule' | 'requiresTargetSystem' | 'requiresVpnDetails'>): string {
  const parts: string[] = [];
  const short = (rule: FieldRule) => (rule === 'Required' ? 'Req' : 'Opt');
  if (item.assetTagRule !== 'Hidden') {
    parts.push(`Asset tag (${short(item.assetTagRule)})`);
  }
  if (item.deviceTypeRule !== 'Hidden') {
    parts.push(`Device type (${short(item.deviceTypeRule)})`);
  }
  if (item.requiresTargetSystem) {
    parts.push('System or application (Req)');
  }
  if (item.requiresVpnDetails) {
    parts.push('VPN start, duration (1–3 mo), reason');
  }

  return parts.length > 0 ? parts.join(', ') : 'None';
}
