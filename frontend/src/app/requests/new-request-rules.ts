import { FieldRule, SubCategory } from '../core/api/requests.models';

export const ASSET_TAG_PATTERN = /^[A-Za-z0-9-]{3,20}$/;

export interface FieldPlan {
  assetTag: FieldRule;
  deviceType: FieldRule;
  targetSystem: FieldRule;
  blocked: boolean;
}

/** What the form shows for a sub-category. */
export function planFields(subCategory: SubCategory | null): FieldPlan {
  if (!subCategory) {
    return { assetTag: 'Hidden', deviceType: 'Hidden', targetSystem: 'Hidden', blocked: false };
  }

  return {
    assetTag: subCategory.assetTagRule,
    deviceType: subCategory.deviceTypeRule,
    targetSystem: subCategory.requiresTargetSystem ? 'Required' : 'Hidden',
    // TEMPORARY (removed in Sprint 3, US-14.1): VPN Access needs its own fields and the approval flow.
    blocked: subCategory.requiresVpnDetails,
  };
}