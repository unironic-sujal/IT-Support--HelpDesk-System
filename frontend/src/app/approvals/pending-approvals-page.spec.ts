import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { ApprovalsService } from '../core/api/approvals.service';
import { PendingApproval } from '../core/api/requests.models';
import { RequestsService } from '../core/api/requests.service';
import { PendingApprovalsPage } from './pending-approvals-page';
import { signal } from '@angular/core';

const item = (id: number): PendingApproval => ({
  approvalId: id,
  requestId: id + 10,
  reference: `IT-0000${id + 10}`,
  title: `Request ${id}`,
  subCategory: 'VPN',
  requesterName: 'Ravi Requester',
  kind: 'SubCategoryApproval',
  approverType: 'ReportingManager',
  requestedAt: '2026-12-08T14:30:00Z',
  requestedByAssigneeName: null,
  requestNote: null,
  justification: 'Because.',
  targetSystem: null,
  vpnStartDate: null,
  vpnDurationMonths: null,
  vpnEndDate: null,
  aiSummary: null,
  rowVersion: 'AAAAAAAAB9E=',
  isOverdue: false,
});

const find = (element: HTMLElement, id: string) => element.querySelector(`[data-testid="${id}"]`);

async function render(
  getPending: ReturnType<typeof vi.fn>,
  requests: Partial<RequestsService> = {},
) {
  const refresh = vi.fn();
  await TestBed.configureTestingModule({
    imports: [PendingApprovalsPage],
    providers: [
      provideRouter([]),
      {
        provide: ApprovalsService,
        useValue: {
          getPending,
          refresh,
          summary: signal({ canApprove: true, pendingCount: 2, reminderAfterWorkingDays: 2 }),
        },
      },
      { provide: RequestsService, useValue: requests },
    ],
  }).compileComponents();

  const fixture = TestBed.createComponent(PendingApprovalsPage);
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
  return { fixture, element: fixture.nativeElement as HTMLElement, refresh };
}

describe('PendingApprovalsPage', () => {
  it('lists the requests and counts them with the reminder rule', async () => {
    const { element, refresh } = await render(vi.fn(() => of([item(1), item(2)])));

    expect(find(element, 'approvals-title-text')?.textContent).toContain('Pending Approvals');
    expect(element.querySelectorAll('[data-testid="approval-card"]')).toHaveLength(2);
    expect(find(element, 'approvals-count-text')?.textContent).toContain('2 awaiting decision');
    expect(find(element, 'approvals-count-text')?.textContent).toContain('2 working days');
    expect(refresh).toHaveBeenCalled();
  });

  it('says so when nothing is waiting', async () => {
    const { element } = await render(vi.fn(() => of([])));

    expect(find(element, 'approvals-empty-card')).not.toBeNull();
    expect(element.querySelectorAll('[data-testid="approval-card"]')).toHaveLength(0);
  });

  it('shows the error with a retry that loads again', async () => {
    const getPending = vi
      .fn()
      .mockReturnValueOnce(
        throwError(
          () => new HttpErrorResponse({ status: 500, error: { status: 500, detail: 'Broken.' } }),
        ),
      )
      .mockReturnValue(of([item(1)]));
    const { element, fixture } = await render(getPending);

    expect(find(element, 'approvals-error')).not.toBeNull();
    (find(element, 'error-state-retry-btn') as HTMLButtonElement).click();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(getPending).toHaveBeenCalledTimes(2);
    expect(element.querySelectorAll('[data-testid="approval-card"]')).toHaveLength(1);
  });

  it('loads the list again after a decision', async () => {
    const getPending = vi
      .fn()
      .mockReturnValueOnce(of([item(1), item(2)]))
      .mockReturnValue(of([item(2)]));
    const approve = vi.fn(() => of({ assigneeName: null }));
    const { element, fixture } = await render(getPending, {
      approve,
    } as unknown as Partial<RequestsService>);

    (find(element, 'approval-card-approve-btn') as HTMLButtonElement).click();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(getPending).toHaveBeenCalledTimes(2);
    expect(element.querySelectorAll('[data-testid="approval-card"]')).toHaveLength(1);
  });
});
