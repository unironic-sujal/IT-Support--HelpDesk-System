import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { PendingApproval, RequestDetail } from '../core/api/requests.models';
import { RequestsService } from '../core/api/requests.service';
import { Notifier } from '../core/ui/notifier';
import { ApprovalCard } from './approval-card';

const vpn: PendingApproval = {
  approvalId: 4,
  requestId: 12,
  reference: 'IT-000012',
  title: 'VPN access for the audit',
  subCategory: 'VPN',
  requesterName: 'Ravi Requester',
  kind: 'SubCategoryApproval',
  approverType: 'ReportingManager',
  requestedAt: '2026-12-08T14:30:00Z',
  requestedByAssigneeName: null,
  requestNote: null,
  justification: 'I need to reach the finance share during the audit.',
  targetSystem: 'Finance share',
  vpnStartDate: '2026-12-15',
  vpnDurationMonths: 3,
  vpnEndDate: '2027-03-14',
  aiSummary: null,
  rowVersion: 'AAAAAAAAB9E=',
  isOverdue: false,
};

const hold: PendingApproval = {
  ...vpn,
  kind: 'AssigneeHold',
  approverType: 'Admin',
  requestedByAssigneeName: 'Sam Assignee',
  vpnStartDate: null,
  vpnDurationMonths: null,
  vpnEndDate: null,
  targetSystem: null,
};

const find = (element: HTMLElement, id: string) => element.querySelector(`[data-testid="${id}"]`);
const click = (element: HTMLElement, id: string) =>
  (find(element, id) as HTMLButtonElement).click();

function problem(status: number, detail: string): HttpErrorResponse {
  return new HttpErrorResponse({ status, error: { status, detail } });
}

async function render(item: PendingApproval, service: Partial<RequestsService> = {}) {
  await TestBed.configureTestingModule({
    imports: [ApprovalCard],
    providers: [provideRouter([]), { provide: RequestsService, useValue: service }],
  }).compileComponents();

  const fixture: ComponentFixture<ApprovalCard> = TestBed.createComponent(ApprovalCard);
  fixture.componentRef.setInput('item', item);
  const decided = vi.fn();
  const stale = vi.fn();
  fixture.componentInstance.decided.subscribe(decided);
  fixture.componentInstance.stale.subscribe(stale);
  fixture.detectChanges();
  await fixture.whenStable();
  return { fixture, element: fixture.nativeElement as HTMLElement, decided, stale };
}

describe('ApprovalCard', () => {
  it('shows the VPN dates, the system, the approver type and what the requester wrote', async () => {
    const { element } = await render(vpn);

    expect(find(element, 'approval-card-reference-text')?.textContent).toContain('IT-000012');
    expect(find(element, 'approval-card-requester-text')?.textContent).toContain('Ravi Requester');
    expect(find(element, 'approval-card-start-text')?.textContent).toContain('15 Dec 2026');
    expect(find(element, 'approval-card-duration-text')?.textContent).toContain(
      '3 months (max allowed)',
    );
    expect(find(element, 'approval-card-expiry-text')?.textContent).toContain('14 Mar 2027');
    expect(find(element, 'approval-card-system-text')?.textContent).toContain('Finance share');
    expect(find(element, 'approval-card-approver-type-text')?.textContent).toContain(
      'Reporting Manager',
    );
    expect(find(element, 'approval-card-justification-text')?.textContent).toContain(
      'finance share',
    );
    expect(find(element, 'approval-card-ai-summary-text')).toBeNull();
    expect(find(element, 'approval-card-approve-btn')?.textContent).toContain(
      'Approve & auto-assign',
    );
  });

  it('flags an approval that has waited too long', async () => {
    const { element } = await render(vpn);
    expect(find(element, 'approval-card-overdue-chip')).toBeNull();

    TestBed.resetTestingModule();
    const late = await render({ ...vpn, isOverdue: true });
    expect(find(late.element, 'approval-card-overdue-chip')?.textContent).toContain(
      'Waiting too long',
    );
  });

  it('explains an Assignee hold and offers to resume the work', async () => {
    const { element } = await render(hold);

    expect(find(element, 'approval-card-hold-text')?.textContent).toContain('Sam Assignee');
    expect(find(element, 'approval-card-start-text')).toBeNull();
    expect(find(element, 'approval-card-approve-btn')?.textContent).toContain('Approve & resume');
  });

  it('shows what the Assignee wrote when asking, and no box when they wrote nothing', async () => {
    const written = await render({ ...hold, requestNote: 'Needs a licence for the CAD tool.' });
    expect(find(written.element, 'approval-card-note-text')?.textContent).toContain('Needs a licence for the CAD tool.');
    expect(find(written.element, 'approval-card-justification-text')).not.toBeNull();
    TestBed.resetTestingModule();

    const silent = await render(hold);
    expect(find(silent.element, 'approval-card-note-text')).toBeNull();
  });

  it('approves at once and tells the list', async () => {
    const approve = vi.fn(() => of({ assigneeName: 'Sam Assignee' } as RequestDetail));
    const { element, decided, fixture } = await render(vpn, { approve });
    const notifier = TestBed.inject(Notifier);

    click(element, 'approval-card-approve-btn');
    fixture.detectChanges();

    expect(approve).toHaveBeenCalledWith(12, null, null);
    expect(decided).toHaveBeenCalledTimes(1);
    expect(notifier.toasts()[0].message).toContain('assigned to Sam Assignee');
  });

  it('will not reject without a reason', async () => {
    const reject = vi.fn(() => of({} as RequestDetail));
    const { element, fixture, decided } = await render(vpn, { reject });

    click(element, 'approval-card-reject-btn');
    fixture.detectChanges();
    click(element, 'approval-card-reject-confirm-btn');
    fixture.detectChanges();

    expect(reject).not.toHaveBeenCalled();
    expect(decided).not.toHaveBeenCalled();
    expect(find(element, 'approval-card-error-text')?.textContent).toContain('Say why');
  });

  it('rejects with the reason that was typed', async () => {
    const reject = vi.fn(() => of({} as RequestDetail));
    const { element, fixture, decided } = await render(vpn, { reject });

    click(element, 'approval-card-reject-btn');
    fixture.detectChanges();
    const input = find(element, 'approval-card-reject-input') as HTMLInputElement;
    input.value = '  Not needed for this project.  ';
    input.dispatchEvent(new Event('input'));
    click(element, 'approval-card-reject-confirm-btn');
    fixture.detectChanges();

    expect(reject).toHaveBeenCalledWith(12, 'Not needed for this project.', null);
    expect(decided).toHaveBeenCalledTimes(1);
  });

  it('closes the reject box on cancel', async () => {
    const { element, fixture } = await render(vpn);

    click(element, 'approval-card-reject-btn');
    fixture.detectChanges();
    expect(find(element, 'approval-card-reject-box')).not.toBeNull();

    click(element, 'approval-card-reject-cancel-btn');
    fixture.detectChanges();
    expect(find(element, 'approval-card-reject-box')).toBeNull();
  });

  it('shows the problem and asks the list to reload when someone decided first', async () => {
    const approve = vi.fn(() =>
      throwError(() => problem(409, 'This request has already been decided.')),
    );
    const { element, fixture, stale, decided } = await render(vpn, { approve });

    click(element, 'approval-card-approve-btn');
    fixture.detectChanges();

    expect(find(element, 'approval-card-error-text')?.textContent).toContain(
      'already been decided',
    );
    expect(stale).toHaveBeenCalledTimes(1);
    expect(decided).not.toHaveBeenCalled();
    expect(TestBed.inject(Notifier).toasts()[0].tone).toBe('error');
  });
});
