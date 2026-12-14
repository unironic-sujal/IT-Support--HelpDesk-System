import { describe, expect, it } from 'vitest';
import { SubCategory } from '../core/api/requests.models';
import { IntakeDraft } from '../core/api/ai.models';
import { draftFormValues, planFields, todayUtc, vpnEndDate } from './new-request-rules';

const hardware: SubCategory = {
  id: 1,
  name: 'Hardware',
  description: 'Faults with devices',
  defaultPriority: 'Medium',
  minimumPriority: 'Low',
  slaTargetMinutes: 1440,
  requiresApproval: false,
  assetTagRule: 'Required',
  deviceTypeRule: 'Required',
  requiresTargetSystem: false,
  requiresVpnDetails: false,
};

describe('planFields', () => {
  it('shows no extra fields before a sub-category is chosen', () => {
    expect(planFields(null)).toEqual({ assetTag: 'Hidden', deviceType: 'Hidden', targetSystem: 'Hidden', vpn: false });
  });

  it('requires asset tag and device type for Hardware', () => {
    const plan = planFields(hardware);

    expect(plan.assetTag).toBe('Required');
    expect(plan.deviceType).toBe('Required');
    expect(plan.targetSystem).toBe('Hidden');
  });

  it('hides everything for a sub-category with no extra fields', () => {
    const plan = planFields({ ...hardware, assetTagRule: 'Hidden', deviceTypeRule: 'Hidden' });

    expect(plan).toEqual({ assetTag: 'Hidden', deviceType: 'Hidden', targetSystem: 'Hidden', vpn: false });
  });

  it('requires the system or application for Account & Access', () => {
    const plan = planFields({ ...hardware, assetTagRule: 'Hidden', deviceTypeRule: 'Hidden', requiresTargetSystem: true });

    expect(plan.targetSystem).toBe('Required');
  });

  it('shows the VPN fields only for VPN Access', () => {
    expect(planFields({ ...hardware, requiresVpnDetails: true }).vpn).toBe(true);
    expect(planFields(hardware).vpn).toBe(false);
  });
});

describe('vpnEndDate', () => {
  it.each([
    ['2026-12-01', 3, '2027-02-28'],
    ['2026-12-07', 3, '2027-03-06'],
    ['2026-12-15', 1, '2027-01-14'],
    ['2026-01-31', 1, '2026-02-27'],
    ['2027-11-30', 3, '2028-02-28'],
  ])('%s for %i months ends on %s', (start, months, end) => {
    expect(vpnEndDate(start, months)).toBe(end);
  });

  it('gives nothing for an unusable start or duration', () => {
    expect(vpnEndDate('', 3)).toBeNull();
    expect(vpnEndDate('not a date', 3)).toBeNull();
    expect(vpnEndDate('2026-12-01', 0)).toBeNull();
    expect(vpnEndDate('2026-12-01', 1.5)).toBeNull();
  });
});

describe('todayUtc', () => {
  it('is the UTC day, as the server counts it', () => {
    expect(todayUtc(Date.UTC(2026, 11, 1, 23, 30))).toBe('2026-12-01');
  });
});

describe('draftFormValues', () => {
  const draft: IntakeDraft = {
    subCategoryId: 1,
    subCategoryName: 'Hardware',
    title: 'Laptop will not boot',
    description: 'It shows a black screen.',
    assetTag: 'LT-4521',
    deviceType: 'Laptop',
    targetSystem: 'Jira',
    vpnStartDate: '2026-12-21',
    vpnDurationMonths: 2,
    vpnReason: 'Working from the Berlin office.',
  };

  it('takes the fields the sub-category shows and leaves the rest', () => {
    expect(draftFormValues(draft, planFields(hardware))).toEqual({
      title: 'Laptop will not boot',
      description: 'It shows a black screen.',
      assetTag: 'LT-4521',
      deviceType: 'Laptop',
    });
  });

  it('takes the target system and the VPN details only where the form asks for them', () => {
    const vpn = { ...hardware, assetTagRule: 'Hidden', deviceTypeRule: 'Hidden', requiresVpnDetails: true, requiresTargetSystem: true } as SubCategory;

    expect(draftFormValues(draft, planFields(vpn))).toEqual({
      title: 'Laptop will not boot',
      description: 'It shows a black screen.',
      targetSystem: 'Jira',
      vpnStartDate: '2026-12-21',
      vpnDurationMonths: 2,
      vpnReason: 'Working from the Berlin office.',
    });
  });

  it('skips what the draft does not have', () => {
    const sparse: IntakeDraft = { ...draft, title: null, description: null, assetTag: null, deviceType: null };

    expect(draftFormValues(sparse, planFields(hardware))).toEqual({});
  });
});
