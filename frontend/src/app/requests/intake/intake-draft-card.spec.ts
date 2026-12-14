import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { IntakeDraft, IntakeMissing } from '../../core/api/ai.models';
import { SubCategory } from '../../core/api/requests.models';
import { IntakeDraftCard } from './intake-draft-card';

const sub = (over: Partial<SubCategory> = {}): SubCategory => ({
  id: 7,
  name: 'VPN Access',
  description: 'Remote access.',
  defaultPriority: 'Medium',
  minimumPriority: 'Low',
  slaTargetMinutes: 480,
  requiresApproval: true,
  assetTagRule: 'Hidden',
  deviceTypeRule: 'Hidden',
  requiresTargetSystem: false,
  requiresVpnDetails: true,
  ...over,
});

const draft = (over: Partial<IntakeDraft> = {}): IntakeDraft => ({
  subCategoryId: 7,
  subCategoryName: 'VPN Access',
  title: 'VPN access for the Berlin trip',
  description: 'I need VPN while I work from Berlin.',
  assetTag: null,
  deviceType: null,
  targetSystem: null,
  vpnStartDate: '2026-12-21',
  vpnDurationMonths: 2,
  vpnReason: 'Working from the Berlin office for two months.',
  ...over,
});

function render(input: {
  draft: IntakeDraft;
  missing?: IntakeMissing[];
  ready?: boolean;
  subCategory?: SubCategory | null;
}) {
  const fixture = TestBed.createComponent(IntakeDraftCard);
  fixture.componentRef.setInput('draft', input.draft);
  fixture.componentRef.setInput('missing', input.missing ?? []);
  fixture.componentRef.setInput('ready', input.ready ?? false);
  fixture.componentRef.setInput(
    'subCategory',
    input.subCategory === undefined ? sub() : input.subCategory,
  );
  fixture.componentRef.setInput('label', 'Basic assistant');
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  const byId = (id: string) => element.querySelector<HTMLElement>(`[data-testid="${id}"]`);
  return {
    fixture,
    byId,
    all: (id: string) => Array.from(element.querySelectorAll(`[data-testid="${id}"]`)),
  };
}

describe('IntakeDraftCard', () => {
  it('shows the sub-category, its rules, the title, the description and the VPN details', () => {
    const { byId } = render({ draft: draft(), ready: true });

    expect(byId('intake-draft-subcategory-text')?.textContent?.trim()).toBe('VPN Access');
    expect(byId('intake-draft-priority-badge')).not.toBeNull();
    expect(byId('intake-draft-approval-text')?.textContent).toContain(
      'reporting manager approves it first',
    );
    expect(byId('intake-draft-title-text')?.textContent?.trim()).toBe(
      'VPN access for the Berlin trip',
    );
    expect(byId('intake-draft-description-text')?.textContent).toContain('Berlin');
    expect(byId('intake-draft-vpn-start-text')?.textContent?.trim()).toBe('21 Dec 2026');
    expect(byId('intake-draft-vpn-months-text')?.textContent?.trim()).toBe('2 months');
    expect(byId('intake-draft-vpn-reason-text')?.textContent).toContain('Berlin office');
    expect(byId('intake-draft-asset-tag-text')).toBeNull();
  });

  it('shows the hardware details and says one month in the singular', () => {
    const { byId } = render({
      draft: draft({ assetTag: 'LT-4521', deviceType: 'Laptop', vpnDurationMonths: 1 }),
      subCategory: sub({ requiresApproval: false }),
    });

    expect(byId('intake-draft-asset-tag-text')?.textContent?.trim()).toBe('LT-4521');
    expect(byId('intake-draft-device-type-text')?.textContent?.trim()).toBe('Laptop');
    expect(byId('intake-draft-vpn-months-text')?.textContent?.trim()).toBe('1 month');
    expect(byId('intake-draft-approval-text')?.textContent).toContain('No manager approval');
  });

  it('lists what is still needed instead of saying it is complete', () => {
    const { byId, all } = render({
      draft: draft({ vpnStartDate: null }),
      missing: [
        { field: 'vpnStartDate', label: 'Start date' },
        { field: 'vpnReason', label: 'Business justification' },
      ],
    });

    expect(all('intake-draft-missing-text').map((item) => item.textContent?.trim())).toEqual([
      'Start date',
      'Business justification',
    ]);
    expect(byId('intake-draft-ready-text')).toBeNull();
    expect(byId('intake-use-draft-btn')?.textContent).toContain('Continue in the form');
  });

  it('says the form has everything when the draft is ready', () => {
    const { byId } = render({ draft: draft(), ready: true });

    expect(byId('intake-draft-missing')).toBeNull();
    expect(byId('intake-draft-ready-text')).not.toBeNull();
    expect(byId('intake-use-draft-btn')?.textContent).toContain('Review in the form');
  });

  it('says it is still working out the kind of request, and cannot be used yet', () => {
    const { byId } = render({
      draft: draft({
        subCategoryId: null,
        subCategoryName: null,
        title: null,
        description: null,
        vpnStartDate: null,
        vpnDurationMonths: null,
        vpnReason: null,
      }),
      subCategory: null,
    });

    expect(byId('intake-draft-subcategory-text')?.textContent?.trim()).toBe('Not chosen yet');
    expect(byId('intake-draft-rules')).toBeNull();
    expect(byId('intake-draft-title-text')).toBeNull();
    expect((byId('intake-use-draft-btn') as HTMLButtonElement).disabled).toBe(true);
  });

  it('names its source', () => {
    const { byId } = render({ draft: draft() });

    expect(byId('intake-draft-label-text')?.textContent?.trim()).toBe('Basic assistant');
  });
});
