import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { PriorityBadge } from './priority-badge';
import { StatusBadge } from './status-badge';

describe('badges', () => {
  it('shows the priority as text with a matching class', async () => {
    await TestBed.configureTestingModule({ imports: [PriorityBadge] }).compileComponents();
    const fixture = TestBed.createComponent(PriorityBadge);
    fixture.componentRef.setInput('priority', 'High');
    fixture.detectChanges();
    await fixture.whenStable();

    const badge = (fixture.nativeElement as HTMLElement).querySelector('[data-testid="request-priority-badge"]');
    expect(badge?.textContent?.trim()).toBe('High');
    expect(badge?.className).toContain('bg-error-container');
  });

  it('shows the status with a readable label', async () => {
    await TestBed.configureTestingModule({ imports: [StatusBadge] }).compileComponents();
    const fixture = TestBed.createComponent(StatusBadge);
    fixture.componentRef.setInput('status', 'InProgress');
    fixture.detectChanges();
    await fixture.whenStable();

    const badge = (fixture.nativeElement as HTMLElement).querySelector('[data-testid="request-status-badge"]');
    expect(badge?.textContent?.trim()).toBe('In Progress');
  });

  it('shows the hold reason next to Blocked', async () => {
    await TestBed.configureTestingModule({ imports: [StatusBadge] }).compileComponents();
    const fixture = TestBed.createComponent(StatusBadge);
    fixture.componentRef.setInput('status', 'BlockedWaitingForApproval');
    fixture.componentRef.setInput('holdReason', 'ThirdParty');
    fixture.detectChanges();
    await fixture.whenStable();

    const badge = (fixture.nativeElement as HTMLElement).querySelector('[data-testid="request-status-badge"]');
    expect(badge?.textContent?.trim()).toBe('Blocked · Third party');
  });

  it('marks a Critical request more strongly than a High one', async () => {
    await TestBed.configureTestingModule({ imports: [PriorityBadge] }).compileComponents();
    const fixture = TestBed.createComponent(PriorityBadge);
    fixture.componentRef.setInput('priority', 'Critical');
    fixture.detectChanges();
    await fixture.whenStable();

    const badge = (fixture.nativeElement as HTMLElement).querySelector('[data-testid="request-priority-badge"]');
    expect(badge?.textContent?.trim()).toBe('Critical');
    expect(badge?.className).toContain('bg-error ');
  });
});
