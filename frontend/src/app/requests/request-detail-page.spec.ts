import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject, Subject, of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { HistoryEntry, RequestAction, RequestComment, RequestDetail } from '../core/api/requests.models';
import { RequestsService } from '../core/api/requests.service';
import { AttachmentsService } from '../core/api/attachments.service';
import { AttachmentsCard } from './attachments/attachments-card';
import { DEFAULT_ATTACHMENT_RULES } from './attachments/attachment-rules';
import { AuthService } from '../core/auth/auth.service';
import { RequestDetailPage } from './request-detail-page';

const detail: RequestDetail = {
  id: 12,
  reference: 'IT-000012',
  title: 'Docking station is not detected',
  description: 'The dock stopped working.\nIt worked yesterday.',
  category: 'Hardware',
  subCategory: 'Hardware',
  priority: 'Medium',
  status: 'BlockedWaitingForApproval',
  holdReason: 'Approval',
  requesterName: 'Ravi Requester',
  assigneeName: null,
  assetTag: 'LT-20489',
  deviceType: 'Laptop',
  targetSystem: null,
  vpnStartDate: null,
  vpnDurationMonths: null,
  vpnReason: null,
  vpnExpiryDate: null,
  approval: null,
  slaTargetMinutes: 1440,
  createdAt: '2026-12-08T14:30:00Z',
  updatedAt: '2026-12-08T14:30:00Z',
  resolvedAt: null,
  minimumPriority: 'Low',
  reopenCount: 0,
  requesterReplied: false,
  reassignAsk: null,
  sla: {
    state: 'Paused',
    dueAt: null,
    targetMinutes: 1440,
    usedMinutes: 200,
    remainingMinutes: 1240,
  },
  actions: ['Comment'],
  priorityOptions: [],
  assigneeOptions: [],
  rating: null,
  rowVersion: 'AAAAAAAAB9E=',
};

const staffDetail: RequestDetail = {
  ...detail,
  status: 'InProgress',
  holdReason: null,
  assigneeName: 'Sam Assignee',
  sla: {
    state: 'OnTrack',
    dueAt: '2099-01-01T00:00:00Z',
    targetMinutes: 1440,
    usedMinutes: 100,
    remainingMinutes: 1340,
  },
  actions: ['Hold', 'Resolve', 'ChangePriority', 'AddInternalNote', 'Comment'],
  priorityOptions: [
    { priority: 'Critical', slaTargetMinutes: 240 },
    { priority: 'High', slaTargetMinutes: 480 },
  ],
};

const comments: RequestComment[] = [
  {
    id: 1,
    authorId: 7,
    authorName: 'Sam Assignee',
    authorRole: 'Assignee',
    body: 'Which dock is it?',
    isInternal: false,
    createdAt: '2026-12-08T15:00:00Z',
    kind: 'Reply',
    holdReason: null,
  },
  {
    id: 2,
    authorId: 7,
    authorName: 'Sam Assignee',
    authorRole: 'Assignee',
    body: 'Probably the firmware.',
    isInternal: true,
    createdAt: '2026-12-08T15:05:00Z',
    kind: 'Reply',
    holdReason: null,
  },
];

const history: HistoryEntry[] = [
  {
    id: 1,
    eventType: 'Created',
    oldValue: null,
    newValue: 'New',
    reason: null,
    actorName: 'Ravi Requester',
    createdAt: '2026-12-08T14:30:00Z',
  },
  {
    id: 2,
    eventType: 'StatusChanged',
    oldValue: 'New',
    newValue: 'InProgress',
    reason: null,
    actorName: 'Sam Assignee',
    createdAt: '2026-12-08T14:42:00Z',
  },
];

let lastFixture: ComponentFixture<RequestDetailPage>;
let routeParams: BehaviorSubject<ReturnType<typeof convertToParamMap>>;

async function render(service: Partial<RequestsService>, role = 'Requester') {
  routeParams = new BehaviorSubject(convertToParamMap({ id: '12' }));
  await TestBed.configureTestingModule({
    imports: [RequestDetailPage],
    providers: [
      provideRouter([]),
      { provide: RequestsService, useValue: { getComments: () => of([]), ...service } },
      { provide: AttachmentsService, useValue: { rules: signal(DEFAULT_ATTACHMENT_RULES), loadRules: () => undefined, list: () => of([]) } },
      {
        provide: AuthService,
        useValue: { user: () => ({ role }), landingPath: () => '/my-requests' },
      },
      { provide: ActivatedRoute, useValue: { paramMap: routeParams } },
    ],
  }).compileComponents();

  const fixture = TestBed.createComponent(RequestDetailPage);
  lastFixture = fixture;
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
  return fixture.nativeElement as HTMLElement;
}

const find = (element: HTMLElement, id: string) => element.querySelector(`[data-testid="${id}"]`);

describe('RequestDetailPage', () => {
  it('shows the request, its SLA target, the hold notice and the history newest first', async () => {
    const element = await render({ getById: () => of(detail), getHistory: () => of(history) });

    expect(find(element, 'request-detail-reference-text')?.textContent).toContain('IT-000012');
    expect(find(element, 'request-detail-title-text')?.textContent).toContain('Docking station');
    expect(find(element, 'request-detail-sla-target-text')?.textContent?.trim()).toBe(
      '24h (Medium)',
    );
    expect(find(element, 'request-detail-assignee-text')?.textContent?.trim()).toBe('Unassigned');
    expect(find(element, 'request-detail-hold-notice')).not.toBeNull();
    expect(find(element, 'request-detail-back-link')?.textContent).toContain('Back to My Requests');

    const items = Array.from(element.querySelectorAll('[data-testid="request-history-item"]')).map(
      (item) => item.textContent ?? '',
    );
    expect(items).toHaveLength(2);
    expect(items[0]).toContain('Work started');
    expect(items[1]).toContain('Request created');
  });

  it.each([
    ['Requester', false, 'Reply on the request to move it forward'],
    ['Requester', true, 'You have replied'],
    ['Assignee', false, 'Waiting for the requester to reply'],
    ['Assignee', true, 'The requester has replied'],
  ])('tells the %s whose turn it is (answered: %s)', async (role, requesterReplied, notice) => {
    const held: RequestDetail = {
      ...detail,
      status: 'BlockedWaitingForApproval',
      holdReason: 'Information',
      requesterReplied,
      actions: role === 'Assignee' ? ['Resume', 'Comment'] : ['Comment'],
    };
    const element = await render({ getById: () => of(held), getHistory: () => of(history) }, role);

    expect(find(element, 'request-detail-hold-notice')?.textContent).toContain(notice);
  });

  it('updates the notice as soon as the requester has replied', async () => {
    const held: RequestDetail = { ...detail, status: 'BlockedWaitingForApproval', holdReason: 'Information', actions: ['Comment'] };
    let answered = false;
    const element = await render({
      getById: () => of({ ...held, requesterReplied: answered }),
      getHistory: () => of(history),
      addComment: (_id: number, body: string) => {
        answered = true;
        return of({ ...comments[0], id: 9, body, authorRole: 'Requester' as const });
      },
    });
    expect(find(element, 'request-detail-hold-notice')?.textContent).toContain('Reply on the request');

    const box = find(element, 'comment-input') as HTMLTextAreaElement;
    box.value = 'It is a Dell WD19.';
    box.dispatchEvent(new Event('input'));
    (find(element, 'post-comment-btn') as HTMLButtonElement).click();
    await lastFixture.whenStable();
    lastFixture.detectChanges();

    expect(find(element, 'request-detail-hold-notice')?.textContent).toContain('You have replied');
  });

  it('words the history lines for files added and removed, naming who added a file an Admin removed', async () => {
    const files: HistoryEntry[] = [
      {
        id: 3,
        eventType: 'AttachmentAdded',
        oldValue: null,
        newValue: 'screen.png',
        reason: null,
        actorName: 'Ravi Requester',
        createdAt: '2026-12-08T15:00:00Z',
      },
      {
        id: 4,
        eventType: 'AttachmentRemoved',
        oldValue: 'screen.png',
        newValue: null,
        reason: 'Added by Ravi Requester',
        actorName: 'Asha Admin',
        createdAt: '2026-12-08T15:10:00Z',
      },
    ];
    const element = await render({ getById: () => of(detail), getHistory: () => of([...history, ...files]) });

    const items = Array.from(element.querySelectorAll('[data-testid="request-history-item"]')).map(
      (item) => item.textContent ?? '',
    );
    expect(items[0]).toContain('File removed: screen.png');
    expect(items[0]).toContain('Added by Ravi Requester');
    expect(items[0]).toContain('Asha Admin');
    expect(items[1]).toContain('File added: screen.png');
    expect(items[1]).toContain('Ravi Requester');
  });

  it('loads the history again when a file is added or removed, so the new line shows without a reload', async () => {
    const getHistory = vi.fn(() => of(history));
    await render({ getById: () => of(detail), getHistory });
    expect(getHistory).toHaveBeenCalledTimes(1);

    lastFixture.debugElement.query(By.directive(AttachmentsCard)).componentInstance.changed.emit();

    expect(getHistory).toHaveBeenCalledTimes(2);
    expect(getHistory).toHaveBeenLastCalledWith(12);
  });

  it('shows another request when the address changes to its id while this page is open', async () => {
    const other: RequestDetail = { ...detail, id: 13, reference: 'IT-000013', title: 'Printer is jammed' };
    const getById = vi.fn((id: number) => of(id === 13 ? other : detail));
    const getHistory = vi.fn(() => of(history));
    const element = await render({ getById, getHistory });
    expect(find(element, 'request-detail-title-text')?.textContent).toContain('Docking station');

    routeParams.next(convertToParamMap({ id: '13' }));
    lastFixture.detectChanges();
    await lastFixture.whenStable();
    lastFixture.detectChanges();

    expect(getById).toHaveBeenLastCalledWith(13);
    expect(getHistory).toHaveBeenLastCalledWith(13);
    expect(find(element, 'request-detail-reference-text')?.textContent).toContain('IT-000013');
    expect(find(element, 'request-detail-title-text')?.textContent).toContain('Printer is jammed');
  });

  it('does not load again when the address changes to the same id, and ignores a late answer for a request it left', async () => {
    const slow = new Subject<RequestDetail>();
    const other: RequestDetail = { ...detail, id: 13, reference: 'IT-000013', title: 'Printer is jammed' };
    const getById = vi.fn((id: number) => (id === 12 ? slow : of(other)));
    const element = await render({ getById, getHistory: () => of(history) });

    routeParams.next(convertToParamMap({ id: '12' }));
    expect(getById).toHaveBeenCalledTimes(1);

    routeParams.next(convertToParamMap({ id: '13' }));
    lastFixture.detectChanges();
    await lastFixture.whenStable();
    slow.next(detail);
    slow.complete();
    lastFixture.detectChanges();

    expect(find(element, 'request-detail-title-text')?.textContent).toContain('Printer is jammed');
  });

  it('shows who must approve a request that is waiting, with the VPN dates, the planned end and the reason', async () => {
    const vpn: RequestDetail = {
      ...detail,
      subCategory: 'VPN Access',
      vpnStartDate: '2026-12-01',
      vpnDurationMonths: 3,
      vpnReason: 'Client project that needs the internal systems.',
      approval: {
        id: 4,
        kind: 'SubCategoryApproval',
        approverName: 'Meera Manager',
        approverType: 'ReportingManager',
        requestedAt: '2026-12-08T14:30:00Z',
        decision: 'Pending',
        decidedByName: null,
        decidedAt: null,
        decisionReason: null,
        aiSummary: null,
        requestedByName: null,
        requestNote: null,
      },
    };
    const element = await render({ getById: () => of(vpn), getHistory: () => of(history) });

    expect(find(element, 'request-approval-decision-text')?.textContent).toContain(
      'Waiting for a decision',
    );
    expect(find(element, 'request-approval-approver-text')?.textContent).toContain('Meera Manager');
    expect(find(element, 'request-approval-approver-text')?.textContent).toContain(
      'Reporting manager',
    );
    expect(find(element, 'request-detail-vpn-start-text')?.textContent).toContain('01 Dec 2026');
    expect(find(element, 'request-detail-vpn-duration-text')?.textContent?.trim()).toBe('3 months');
    expect(find(element, 'request-detail-vpn-end-text')?.textContent).toContain('28 Feb 2027');
    expect(element.textContent).toContain('Access ends (if approved)');
    expect(find(element, 'request-detail-vpn-reason-text')?.textContent).toContain(
      'Client project',
    );
    expect(find(element, 'request-approval-ai-summary-text')).toBeNull();
  });

  it('shows who asked for an Assignee hold and what they wrote, and nothing of the kind when nobody wrote anything', async () => {
    const held: RequestDetail = {
      ...staffDetail,
      approval: {
        id: 5,
        kind: 'AssigneeHold',
        approverName: 'Asha Admin',
        approverType: 'Admin',
        requestedAt: '2026-12-08T14:30:00Z',
        decision: 'Pending',
        decidedByName: null,
        decidedAt: null,
        decisionReason: null,
        aiSummary: null,
        requestedByName: 'Sam Assignee',
        requestNote: 'Needs a licence for the CAD tool.',
      },
    };
    const element = await render({ getById: () => of(held), getHistory: () => of(history) });

    expect(find(element, 'request-approval-asked-by-text')?.textContent).toContain('Sam Assignee');
    expect(find(element, 'request-approval-note-text')?.textContent).toContain('Needs a licence for the CAD tool.');
    TestBed.resetTestingModule();

    const silent = await render({
      getById: () => of({ ...held, approval: { ...held.approval!, requestNote: null } }),
      getHistory: () => of(history),
    });
    expect(find(silent, 'request-approval-asked-by-text')?.textContent).toContain('Sam Assignee');
    expect(find(silent, 'request-approval-note-text')).toBeNull();
  });

  it('shows the decision, who made it and the reason once decided, and the saved expiry date', async () => {
    const decided: RequestDetail = {
      ...detail,
      status: 'Resolved',
      holdReason: null,
      vpnStartDate: '2026-12-01',
      vpnDurationMonths: 3,
      vpnReason: 'Client project that needs the internal systems.',
      vpnExpiryDate: '2027-02-28',
      approval: {
        id: 4,
        kind: 'SubCategoryApproval',
        approverName: 'Asha Admin',
        approverType: 'AdminFallback',
        requestedAt: '2026-12-08T14:30:00Z',
        decision: 'Approved',
        decidedByName: 'Asha Admin',
        decidedAt: '2026-12-09T09:00:00Z',
        decisionReason: 'Fine for the project.',
        aiSummary: 'Needs VPN for a client project.',
        requestedByName: null,
        requestNote: null,
      },
    };
    const element = await render({ getById: () => of(decided), getHistory: () => of(history) });

    expect(find(element, 'request-approval-decision-text')?.textContent).toContain('Approved');
    expect(find(element, 'request-approval-decided-by-text')?.textContent).toContain('Asha Admin');
    expect(find(element, 'request-approval-reason-text')?.textContent).toContain(
      'Fine for the project.',
    );
    expect(find(element, 'request-approval-ai-summary-text')?.textContent).toContain(
      'AI-generated',
    );
    expect(element.textContent).not.toContain('(if approved)');
    expect(find(element, 'request-detail-vpn-end-text')?.textContent).toContain('28 Feb 2027');
  });

  it('shows no approval card and no VPN fields on an ordinary request', async () => {
    const element = await render({ getById: () => of(detail), getHistory: () => of(history) });

    expect(find(element, 'request-approval-card')).toBeNull();
    expect(find(element, 'request-detail-vpn-start-text')).toBeNull();
  });

  it('offers a requester no workflow buttons and no internal note', async () => {
    const element = await render({
      getById: () => of(detail),
      getHistory: () => of(history),
      getComments: () => of([comments[0]]),
    });

    expect(find(element, 'request-actions')?.children).toHaveLength(0);
    expect(find(element, 'priority-card')).toBeNull();
    expect(find(element, 'comment-internal-tab-btn')).toBeNull();
    expect(find(element, 'post-comment-btn')?.textContent).toContain('Post reply');
    expect(element.querySelectorAll('[data-testid="comment-item"]')).toHaveLength(1);
  });

  it('offers the assignee the actions the API allows, the priority card and internal notes', async () => {
    const element = await render(
      {
        getById: () => of(staffDetail),
        getHistory: () => of(history),
        getComments: () => of(comments),
      },
      'Assignee',
    );

    expect(find(element, 'request-hold-btn')).not.toBeNull();
    expect(find(element, 'request-resolve-btn')).not.toBeNull();
    expect(find(element, 'request-start-btn')).toBeNull();
    expect(find(element, 'priority-card')?.textContent).toContain('Critical (4h SLA)');
    expect(find(element, 'comment-internal-tab-btn')).not.toBeNull();
    expect(find(element, 'comment-internal-chip')?.textContent).toContain('Internal note');
    expect(find(element, 'request-sla-badge-text')?.textContent).toContain('On track');
  });

  it('lets an approver decide, but not reply', async () => {
    const approverDetail: RequestDetail = { ...detail, actions: ['Approve', 'Reject'] };
    const approve = vi.fn(() => of(approverDetail));
    const element = await render(
      { getById: () => of(approverDetail), getHistory: () => of(history), approve },
      'Requester',
    );

    expect(find(element, 'request-approve-btn')).not.toBeNull();
    expect(find(element, 'request-reject-btn')).not.toBeNull();
    expect(find(element, 'post-comment-btn')).toBeNull();
    expect(find(element, 'comment-readonly-text')).not.toBeNull();

    (find(element, 'request-approve-btn') as HTMLButtonElement).click();
    lastFixture.detectChanges();
    (find(element, 'workflow-confirm-btn') as HTMLButtonElement).click();
    lastFixture.detectChanges();

    expect(approve).toHaveBeenCalledWith(12, null, 'AAAAAAAAB9E=');
  });

  it('asks for a reason before it rejects', async () => {
    const approverDetail: RequestDetail = { ...detail, actions: ['Approve', 'Reject'] };
    const reject = vi.fn(() => of(approverDetail));
    const element = await render(
      { getById: () => of(approverDetail), getHistory: () => of(history), reject },
      'Requester',
    );

    (find(element, 'request-reject-btn') as HTMLButtonElement).click();
    lastFixture.detectChanges();
    (find(element, 'workflow-confirm-btn') as HTMLButtonElement).click();
    lastFixture.detectChanges();

    expect(reject).not.toHaveBeenCalled();
  });

  it('shows the attachments card, with the picker only to someone who may attach', async () => {
    const plain = await render({ getById: () => of(detail), getHistory: () => of(history) });
    expect(find(plain, 'attachments-card')).not.toBeNull();
    expect(find(plain, 'attachment-picker')).toBeNull();
  });

  it('offers the picker when the API allows Attach', async () => {
    const element = await render({ getById: () => of({ ...detail, actions: ['Comment', 'Attach'] }), getHistory: () => of(history) });
    expect(find(element, 'attachment-picker')).not.toBeNull();
  });

  it('offers an Admin the assign card with the Assignees and their workload', async () => {
    const adminDetail: RequestDetail = {
      ...staffDetail,
      assigneeName: 'Sam Assignee',
      actions: ['Assign', 'AddInternalNote'],
      assigneeOptions: [
        { id: 3, fullName: 'Neha Assignee', openRequests: 2, isAvailable: true, isCurrent: false },
        { id: 4, fullName: 'Sam Assignee', openRequests: 5, isAvailable: true, isCurrent: true },
        { id: 5, fullName: 'Omar Assignee', openRequests: 1, isAvailable: false, isCurrent: false },
      ],
    };
    const element = await render(
      { getById: () => of(adminDetail), getHistory: () => of(history) },
      'Admin',
    );

    const card = find(element, 'assign-card');
    expect(card?.textContent).toContain('Reassign request');
    expect(card?.textContent).toContain('Neha Assignee · 2 open');
    expect(card?.textContent).toContain('Omar Assignee · 1 open · unavailable');
    expect(card?.textContent).toContain('Sam Assignee · 5 open · current');
    expect(find(element, 'priority-card')).toBeNull();
  });

  it('offers an Assignee to ask for a reassignment, and only when the API allows it', async () => {
    const service = { getHistory: () => of(history) };
    const element = await render({ ...service, getById: () => of({ ...staffDetail, actions: ['AskReassign'] as RequestAction[] }) }, 'Assignee');
    (find(element, 'request-ask-reassign-btn') as HTMLButtonElement).click();
    lastFixture.detectChanges();

    expect(find(element, 'workflow-panel-title-text')?.textContent).toContain('Ask to reassign');
    expect(find(element, 'reassign-ask-card')).toBeNull();

    TestBed.resetTestingModule();
    expect(find(await render({ ...service, getById: () => of(staffDetail) }, 'Assignee'), 'request-ask-reassign-btn')).toBeNull();
  });

  it('takes an Admin from the question to the list of Assignees, or to the answer', async () => {
    Element.prototype.scrollIntoView ??= () => undefined;
    const element = await render(
      {
        getById: () =>
          of({
            ...staffDetail,
            actions: ['Assign', 'DeclineReassignAsk'] as RequestAction[],
            reassignAsk: { askedByName: 'Sam Assignee', reason: 'Wrong team.', askedAt: '2026-12-08T15:00:00Z' },
          }),
        getHistory: () => of(history),
      },
      'Admin',
    );
    document.body.append(element);

    (find(element, 'reassign-ask-decline-btn') as HTMLButtonElement).click();
    lastFixture.detectChanges();
    expect(find(element, 'workflow-panel-title-text')?.textContent).toContain('Leave this request where it is');

    (find(element, 'reassign-ask-choose-btn') as HTMLButtonElement).click();
    lastFixture.detectChanges();
    expect(find(element, 'workflow-panel')).toBeNull();
    expect(document.activeElement).toBe(find(element, 'assign-select'));
    element.remove();
  });

  it('opens the resolve panel and asks for the resolution before sending', async () => {
    const changeStatus = vi.fn(() => of(staffDetail));
    const element = await render(
      { getById: () => of(staffDetail), getHistory: () => of(history), changeStatus },
      'Assignee',
    );

    (find(element, 'request-resolve-btn') as HTMLButtonElement).click();
    lastFixture.detectChanges();
    (find(element, 'workflow-confirm-btn') as HTMLButtonElement).click();

    lastFixture.detectChanges();

    expect(changeStatus).not.toHaveBeenCalled();
    expect(find(element, 'workflow-panel-title-text')?.textContent).toContain('Resolve request');
    expect(element.textContent).toContain('Resolution comment is required.');
  });

  it('says the request was not found on a 404', async () => {
    const notFound = throwError(
      () => new HttpErrorResponse({ status: 404, error: { status: 404, title: 'Not found' } }),
    );
    const element = await render({ getById: () => notFound, getHistory: () => notFound });

    expect(find(element, 'request-detail-not-found-text')?.textContent).toContain('not found');
  });

  it('shows an error with a retry button when the load fails', async () => {
    const failure = throwError(
      () =>
        new HttpErrorResponse({
          status: 500,
          error: { status: 500, title: 'Boom', detail: 'Database is down' },
        }),
    );
    const element = await render({ getById: () => failure, getHistory: () => failure });

    expect(find(element, 'request-detail-error-text')?.textContent).toContain('Database is down');
    expect(find(element, 'error-state-retry-btn')).not.toBeNull();
  });
});
