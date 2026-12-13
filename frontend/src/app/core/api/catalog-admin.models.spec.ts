import { describe, expect, it } from 'vitest';
import { FIELD_RULES, PRIORITY_RANK, SUB_CATEGORY_PRIORITIES, fieldRuleSummary } from './catalog-admin.models';

const rules = (over: Partial<Parameters<typeof fieldRuleSummary>[0]>) => ({
  assetTagRule: 'Hidden' as const,
  deviceTypeRule: 'Hidden' as const,
  requiresTargetSystem: false,
  requiresVpnDetails: false,
  ...over,
});

describe('fieldRuleSummary', () => {
  it('says None when the request form asks for nothing extra', () => {
    expect(fieldRuleSummary(rules({}))).toBe('None');
  });

  it('abbreviates required and optional device fields', () => {
    expect(fieldRuleSummary(rules({ assetTagRule: 'Required', deviceTypeRule: 'Required' }))).toBe('Asset tag (Req), Device type (Req)');
    expect(fieldRuleSummary(rules({ assetTagRule: 'Optional', deviceTypeRule: 'Optional' }))).toBe('Asset tag (Opt), Device type (Opt)');
    expect(fieldRuleSummary(rules({ deviceTypeRule: 'Required' }))).toBe('Device type (Req)');
  });

  it('names the target system and the VPN fields', () => {
    expect(fieldRuleSummary(rules({ requiresTargetSystem: true }))).toBe('System or application (Req)');
    expect(fieldRuleSummary(rules({ requiresVpnDetails: true }))).toBe('VPN start, duration (1–3 mo), reason');
  });
});

describe('priority choices', () => {
  it('never offer Critical, and rank a smaller number as more urgent', () => {
    expect(SUB_CATEGORY_PRIORITIES).toEqual(['High', 'Medium', 'Low']);
    expect(PRIORITY_RANK.High).toBeLessThan(PRIORITY_RANK.Low);
    expect(FIELD_RULES).toEqual(['Hidden', 'Optional', 'Required']);
  });
});
