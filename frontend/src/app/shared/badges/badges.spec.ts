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
    expect(badge?.className).toContain('priority-high');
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
});