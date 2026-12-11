import { describe, expect, it } from 'vitest';
import { SubCategory } from '../core/api/requests.models';
import { planFields } from './new-request-rules';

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
    expect(planFields(null)).toEqual({ assetTag: 'Hidden', deviceType: 'Hidden', targetSystem: 'Hidden', blocked: false });
  });

  it('requires asset tag and device type for Hardware', () => {
    const plan = planFields(hardware);

    expect(plan.assetTag).toBe('Required');
    expect(plan.deviceType).toBe('Required');
    expect(plan.targetSystem).toBe('Hidden');
  });

  it('hides everything for a sub-category with no extra fields', () => {
    const plan = planFields({ ...hardware, assetTagRule: 'Hidden', deviceTypeRule: 'Hidden' });

    expect(plan).toEqual({ assetTag: 'Hidden', deviceType: 'Hidden', targetSystem: 'Hidden', blocked: false });
  });

  it('requires the system or application for Account & Access', () => {
    const plan = planFields({ ...hardware, assetTagRule: 'Hidden', deviceTypeRule: 'Hidden', requiresTargetSystem: true });

    expect(plan.targetSystem).toBe('Required');
  });

  it('blocks VPN Access for now', () => {
    expect(planFields({ ...hardware, requiresVpnDetails: true }).blocked).toBe(true);
  });
});