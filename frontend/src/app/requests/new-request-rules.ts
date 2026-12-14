import { IntakeDraft } from '../core/api/ai.models';
import { DeviceType, FieldRule, SubCategory } from '../core/api/requests.models';

export const ASSET_TAG_PATTERN = /^[A-Za-z0-9-]{3,20}$/;

/** The security policy: VPN access is granted for 1 to 3 whole months (US-14.1). */
export const VPN_MONTH_CHOICES = [1, 2, 3] as const;
export const VPN_MAX_MONTHS = 3;

export interface FieldPlan {
  assetTag: FieldRule;
  deviceType: FieldRule;
  targetSystem: FieldRule;
  vpn: boolean;
}

/** What the form shows for a sub-category. */
export function planFields(subCategory: SubCategory | null): FieldPlan {
  if (!subCategory) {
    return { assetTag: 'Hidden', deviceType: 'Hidden', targetSystem: 'Hidden', vpn: false };
  }

  return {
    assetTag: subCategory.assetTagRule,
    deviceType: subCategory.deviceTypeRule,
    targetSystem: subCategory.requiresTargetSystem ? 'Required' : 'Hidden',
    vpn: subCategory.requiresVpnDetails,
  };
}

/** The form values a chat draft carries. */
export interface DraftFormValues {
  title?: string;
  description?: string;
  assetTag?: string;
  deviceType?: DeviceType;
  targetSystem?: string;
  vpnStartDate?: string;
  vpnDurationMonths?: number;
  vpnReason?: string;
}

/**
 * The values of a chat draft to put in the form. Only what the draft has, and only for fields the sub-category shows, so
 * nothing lands in a field the form hides. The form's own checks still run on all of it.
 */
export function draftFormValues(draft: IntakeDraft, plan: FieldPlan): DraftFormValues {
  const values: DraftFormValues = {};
  if (draft.title) values.title = draft.title;
  if (draft.description) values.description = draft.description;
  if (draft.assetTag && plan.assetTag !== 'Hidden') values.assetTag = draft.assetTag;
  if (draft.deviceType && plan.deviceType !== 'Hidden') values.deviceType = draft.deviceType;
  if (draft.targetSystem && plan.targetSystem !== 'Hidden') values.targetSystem = draft.targetSystem;
  if (plan.vpn) {
    if (draft.vpnStartDate) values.vpnStartDate = draft.vpnStartDate;
    if (draft.vpnDurationMonths) values.vpnDurationMonths = draft.vpnDurationMonths;
    if (draft.vpnReason) values.vpnReason = draft.vpnReason;
  }
  return values;
}

/** The last day of the access: the start date plus the months, minus one day (1 Dec for 3 months ends on 28 Feb). */
export function vpnEndDate(start: string, months: number): string | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(start);
  if (!match || !Number.isInteger(months) || months < 1) {
    return null;
  }

  const [year, month, day] = [Number(match[1]), Number(match[2]) - 1, Number(match[3])];
  const lastDayOfTarget = new Date(Date.UTC(year, month + months + 1, 0)).getUTCDate();
  const target = new Date(Date.UTC(year, month + months, Math.min(day, lastDayOfTarget)));
  target.setUTCDate(target.getUTCDate() - 1);
  return target.toISOString().slice(0, 10);
}

/** Today as yyyy-mm-dd in UTC, the same day the server uses to refuse a start date in the past. */
export function todayUtc(now: number): string {
  return new Date(now).toISOString().slice(0, 10);
}
