import { FieldRule, SubCategory } from '../core/api/requests.models';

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
