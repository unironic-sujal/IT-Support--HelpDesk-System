import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { Routing } from '../core/api/routing.models';
import { RoutingService } from '../core/api/routing.service';
import { RoutingPage } from './routing-page';

const routing: Routing = {
  assignees: [
    { id: 3, fullName: 'Sam Assignee', email: 'sam@helpdesk.local', department: null, isActive: true, isAvailable: true, openRequests: 5, lastAssignedAt: '2026-12-08T14:30:00Z', subCategoryIds: [1] },
    { id: 4, fullName: 'Neha Assignee', email: 'neha@helpdesk.local', department: null, isActive: true, isAvailable: true, openRequests: 0, lastAssignedAt: null, subCategoryIds: [] },
  ],
  subCategories: [
    { id: 1, name: 'Hardware', requiresApproval: false },
    { id: 2, name: 'VPN Access', requiresApproval: true },
  ],
};

async function render(save = vi.fn(() => of(routing))) {
  await TestBed.configureTestingModule({
    imports: [RoutingPage],
    providers: [{ provide: RoutingService, useValue: { get: () => of(routing), save } }],
  }).compileComponents();

  const fixture = TestBed.createComponent(RoutingPage);
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
  return { fixture, element: fixture.nativeElement as HTMLElement, save };
}

const all = (element: HTMLElement, id: string) => Array.from(element.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`));

describe('RoutingPage', () => {
  it('shows every Assignee with workload and availability, and the matrix with who covers what', async () => {
    const { element } = await render();

    expect(all(element, 'routing-assignee-name-text').map((item) => item.textContent?.trim())).toEqual(['Sam Assignee', 'Neha Assignee']);
    expect(all(element, 'routing-open-count-text')[0].textContent).toContain('5 open requests');
    expect(all(element, 'routing-open-count-text')[1].textContent).toContain('0 open requests');
    expect(all(element, 'routing-matrix-row')).toHaveLength(2);
    expect(all(element, 'routing-coverage-text').map((item) => item.textContent?.trim())).toEqual(['1', 'Nobody']);
    expect(all(element, 'routing-link-checkbox').map((box) => (box as HTMLInputElement).checked)).toEqual([true, false, false, false]);
  });

  it('keeps Save disabled until something changes, then sends everything in one request', async () => {
    const { fixture, element, save } = await render();
    const saveButton = () => element.querySelector<HTMLButtonElement>('[data-testid="routing-save-btn"]')!;
    expect(saveButton().disabled).toBe(true);

    all(element, 'routing-availability-toggle')[0].click();
    all(element, 'routing-link-checkbox')[3].click();
    fixture.detectChanges();

    expect(saveButton().disabled).toBe(false);
    expect(all(element, 'routing-availability-toggle')[0].textContent).toContain('Unavailable');

    saveButton().click();

    expect(save).toHaveBeenCalledWith([
      { id: 3, isAvailable: false, subCategoryIds: [1] },
      { id: 4, isAvailable: true, subCategoryIds: [2] },
    ]);
  });

  it('discard puts the screen back to what is saved', async () => {
    const { fixture, element } = await render();

    all(element, 'routing-availability-toggle')[0].click();
    fixture.detectChanges();
    element.querySelector<HTMLButtonElement>('[data-testid="routing-discard-btn"]')!.click();
    fixture.detectChanges();

    expect(all(element, 'routing-availability-toggle')[0].textContent).toContain('Available');
    expect(element.querySelector('[data-testid="routing-discard-btn"]')).toBeNull();
  });
});
