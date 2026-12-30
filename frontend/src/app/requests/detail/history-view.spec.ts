import { describe, expect, it } from 'vitest';
import { HistoryEntry } from '../../core/api/requests.models';
import { HistoryItem, buildHistory } from './history-view';

/** A moment on 23 December 2026 in the local time zone, so the tests do not depend on where they run. */
const at = (hour: number, minute = 0, day = 23): string =>
  new Date(2026, 11, day, hour, minute).toISOString();

let nextId = 1;
const entry = (over: Partial<HistoryEntry>): HistoryEntry => ({
  id: nextId++,
  eventType: 'StatusChanged',
  oldValue: null,
  newValue: null,
  reason: null,
  actorName: 'Sam Assignee',
  createdAt: at(12),
  ...over,
});

const status = (from: string, to: string, over: Partial<HistoryEntry> = {}) =>
  entry({ eventType: 'StatusChanged', oldValue: from, newValue: to, ...over });

const now = new Date(2026, 11, 23, 18, 0);
const items = (entries: HistoryEntry[]): HistoryItem[] =>
  buildHistory(entries, now).flatMap((group) => group.items);
const only = (one: HistoryEntry): HistoryItem => items([one])[0];

describe('buildHistory', () => {
  it('shows the newest first and a heading for each day', () => {
    const groups = buildHistory(
      [
        entry({ eventType: 'Created', newValue: 'New', createdAt: at(9, 0, 21) }),
        entry({ eventType: 'Assigned', newValue: 'Sam Assignee', createdAt: at(9, 1, 21) }),
        status('New', 'InProgress', { createdAt: at(10, 0, 22) }),
        status('InProgress', 'Resolved', { createdAt: at(11, 0, 23) }),
      ],
      now,
    );

    expect(groups.map((group) => group.label)).toEqual(['Today', 'Yesterday', 'Mon 21 Dec']);
    expect(groups.map((group) => group.items.map((item) => item.title))).toEqual([
      ['Resolved'],
      ['Work started'],
      ['Assigned to Sam Assignee', 'Request created'],
    ]);
  });

  it('leaves nothing out and does not change the list it was given', () => {
    const list = [
      entry({ eventType: 'Created' }),
      entry({ eventType: 'ReminderSent' }),
      entry({ eventType: 'Something new' }),
    ];
    const ids = list.map((item) => item.id);

    expect(
      items(list)
        .map((item) => item.id)
        .sort(),
    ).toEqual([...ids].sort());
    expect(list.map((item) => item.id)).toEqual(ids);
  });

  it('is empty when there is no history', () => {
    expect(buildHistory([], now)).toEqual([]);
  });

  it('says an entry made by the system is automatic', () => {
    expect(
      only(entry({ eventType: 'Assigned', newValue: 'Sam Assignee', actorName: 'System' }))
        .automatic,
    ).toBe(true);
    expect(
      only(entry({ eventType: 'Assigned', newValue: 'Sam Assignee', actorName: 'Asha Admin' }))
        .automatic,
    ).toBe(false);
  });
});

describe('buildHistory: status changes', () => {
  it('says work started', () => {
    expect(only(status('New', 'InProgress'))).toMatchObject({
      icon: 'bolt',
      tone: 'info',
      title: 'Work started',
      notes: [],
    });
  });

  it('says why a request was put on hold, in words and not codes', () => {
    expect(
      only(status('InProgress', 'BlockedWaitingForApproval', { reason: 'Information' })),
    ).toMatchObject({
      icon: 'pause_circle',
      tone: 'warning',
      title: 'Put on hold',
      notes: ['Waiting for information from the requester'],
    });
    expect(
      only(status('InProgress', 'BlockedWaitingForApproval', { reason: 'ThirdParty' })).notes,
    ).toEqual(['Waiting for a third party']);
    expect(
      only(status('InProgress', 'BlockedWaitingForApproval', { reason: 'Approval' })).notes,
    ).toEqual(['Waiting for approval']);
  });

  it('says how long a hold lasted when work resumes', () => {
    const [resumed] = items([
      status('InProgress', 'BlockedWaitingForApproval', {
        reason: 'Information',
        createdAt: at(10, 0),
      }),
      status('BlockedWaitingForApproval', 'InProgress', { createdAt: at(12, 10) }),
    ]);

    expect(resumed).toMatchObject({ title: 'Work resumed', notes: ['On hold for 2 h 10 min'] });
  });

  it('measures each hold from its own start', () => {
    const list = items([
      status('InProgress', 'BlockedWaitingForApproval', {
        reason: 'Information',
        createdAt: at(8, 0),
      }),
      status('BlockedWaitingForApproval', 'InProgress', { createdAt: at(9, 0) }),
      status('InProgress', 'BlockedWaitingForApproval', {
        reason: 'ThirdParty',
        createdAt: at(11, 0),
      }),
      status('BlockedWaitingForApproval', 'InProgress', { createdAt: at(11, 20) }),
    ]);

    expect(list[0].notes).toEqual(['On hold for 20 min']);
    expect(list[2].notes).toEqual(['On hold for 1 h']);
  });

  it('says a resume after approval was after approval, with how long it waited', () => {
    const [resumed] = items([
      status('InProgress', 'BlockedWaitingForApproval', {
        reason: 'Approval',
        createdAt: at(9, 0),
      }),
      status('BlockedWaitingForApproval', 'InProgress', {
        reason: 'Approved',
        actorName: 'System',
        createdAt: at(9, 30),
      }),
    ]);

    expect(resumed).toMatchObject({
      title: 'Work resumed',
      notes: ['After approval', 'On hold for 30 min'],
    });
  });

  it('says nothing about a duration it cannot know', () => {
    expect(only(status('BlockedWaitingForApproval', 'InProgress')).notes).toEqual([]);
  });

  it('says an approved request with nobody to take it is back in the queue', () => {
    expect(only(status('BlockedWaitingForApproval', 'New', { reason: 'Approved' }))).toMatchObject({
      title: 'Back in the queue',
      notes: ['Approved, waiting for an Assignee'],
    });
  });

  it('says an approved request that waited for an Assignee has one now', () => {
    expect(
      only(status('New', 'InProgress', { reason: 'Approved request assigned' })).notes,
    ).toEqual(['Approved request, now assigned']);
  });

  it('says resolved, and says a rejection closed the request', () => {
    expect(only(status('InProgress', 'Resolved'))).toMatchObject({
      icon: 'task_alt',
      tone: 'success',
      title: 'Resolved',
    });
    expect(
      only(status('BlockedWaitingForApproval', 'Resolved', { reason: 'Rejected by the approver' })),
    ).toMatchObject({
      icon: 'cancel',
      tone: 'error',
      title: 'Closed: rejected by the approver',
    });
  });

  it('shows a reason it does not know as it was written, and a status it does not know as unknown', () => {
    expect(only(status('InProgress', 'Resolved', { reason: 'Fixed by magic' })).notes).toEqual([
      'Fixed by magic',
    ]);
    expect(only(status('Archived', 'Deleted')).title).toBe('Status changed: unknown to unknown');
  });
});

describe('buildHistory: the other events', () => {
  it('says a request was created', () => {
    expect(only(entry({ eventType: 'Created', newValue: 'New' }))).toMatchObject({
      icon: 'add',
      tone: 'primary',
      title: 'Request created',
    });
  });

  it('says whether the priority was raised or lowered, what it was, and why', () => {
    expect(
      only(
        entry({
          eventType: 'PriorityChanged',
          oldValue: 'Medium',
          newValue: 'High',
          reason: 'Two people are affected.',
        }),
      ),
    ).toMatchObject({
      icon: 'arrow_upward',
      tone: 'warning',
      title: 'Priority raised to High',
      notes: ['Was Medium', 'Two people are affected.'],
    });
    expect(
      only(
        entry({
          eventType: 'PriorityChanged',
          oldValue: 'Critical',
          newValue: 'Low',
          reason: 'It was a test.',
        }),
      ),
    ).toMatchObject({
      icon: 'arrow_downward',
      tone: 'neutral',
      title: 'Priority lowered to Low',
    });
    expect(
      only(entry({ eventType: 'PriorityChanged', oldValue: 'Urgent', newValue: 'High' })).title,
    ).toBe('Priority changed: Urgent to High');
  });

  it('says who the request was assigned to, reassigned to, or taken from', () => {
    expect(
      only(
        entry({
          eventType: 'Assigned',
          newValue: 'Kiran Joshi',
          reason: 'Assigned automatically',
          actorName: 'System',
        }),
      ),
    ).toMatchObject({
      icon: 'assignment_ind',
      title: 'Assigned to Kiran Joshi',
      notes: ['Assigned automatically'],
    });
    expect(
      only(entry({ eventType: 'Assigned', oldValue: 'Kiran Joshi', newValue: 'Sam Assignee' }))
        .title,
    ).toBe('Reassigned from Kiran Joshi to Sam Assignee');
    expect(only(entry({ eventType: 'Assigned', oldValue: 'Kiran Joshi' })).title).toBe(
      'Assignee removed',
    );
  });

  it('names who approval was asked of, and how that was decided', () => {
    expect(
      only(
        entry({
          eventType: 'ApprovalRequested',
          newValue: 'Meera Manager',
          reason: 'Reporting manager',
          actorName: 'System',
        }),
      ),
    ).toMatchObject({
      icon: 'pending_actions',
      title: 'Approval requested from Meera Manager',
      notes: ['Reporting manager'],
    });
    expect(only(entry({ eventType: 'ApprovalRequested' })).title).toBe('Approval requested');
  });

  it('shows the approver’s note on an approval and the reason on a rejection', () => {
    expect(
      only(entry({ eventType: 'Approved', newValue: 'Approved', reason: 'Go ahead.' })),
    ).toMatchObject({
      icon: 'check_circle',
      tone: 'success',
      title: 'Approved',
      notes: ['Go ahead.'],
    });
    expect(only(entry({ eventType: 'Approved', newValue: 'Approved' })).notes).toEqual([]);
    expect(
      only(entry({ eventType: 'Rejected', newValue: 'Rejected', reason: 'No budget.' })),
    ).toMatchObject({
      icon: 'cancel',
      tone: 'error',
      title: 'Rejected',
      notes: ['No budget.'],
    });
  });

  it('says an Assignee asked to reassign it and how that ended', () => {
    expect(only(entry({ eventType: 'ReassignAsked', reason: 'Wrong team.' }))).toMatchObject({
      title: 'Asked to reassign',
      notes: ['Wrong team.'],
    });
    expect(only(entry({ eventType: 'ReassignDeclined', reason: 'Please keep it.' }))).toMatchObject({
      title: 'Stays with the Assignee',
      notes: ['Please keep it.'],
    });
    expect(only(entry({ eventType: 'ReassignWithdrawn' }))).toMatchObject({
      title: 'No longer asks to reassign',
      notes: [],
    });
  });

  it('says a request was reopened and why', () => {
    expect(only(entry({ eventType: 'Reopened', reason: 'It broke again.' }))).toMatchObject({
      icon: 'refresh',
      tone: 'info',
      title: 'Request reopened',
      notes: ['It broke again.'],
    });
  });

  it('writes the day the VPN access ends, and falls back when it cannot read one', () => {
    expect(only(entry({ eventType: 'VpnExpirySet', newValue: '2027-02-28' })).title).toBe(
      'VPN access ends 28 Feb 2027',
    );
    expect(only(entry({ eventType: 'VpnExpirySet', newValue: 'soon' })).title).toBe(
      'VPN expiry date set',
    );
    expect(only(entry({ eventType: 'VpnExpirySet' })).title).toBe('VPN expiry date set');
  });

  it('says a rating, a changed rating and its comment', () => {
    expect(only(entry({ eventType: 'Rated', newValue: '4', reason: 'Quick.' }))).toMatchObject({
      title: 'Rated 4 of 5',
      notes: ['Quick.'],
    });
    expect(only(entry({ eventType: 'Rated', oldValue: '4', newValue: '5' })).title).toBe(
      'Rating changed: 4 to 5 of 5',
    );
  });

  it('says a file was added or removed, and who added a file somebody else removed', () => {
    expect(only(entry({ eventType: 'AttachmentAdded', newValue: 'screen.png' }))).toMatchObject({
      icon: 'attach_file',
      title: 'File added: screen.png',
    });
    expect(
      only(
        entry({
          eventType: 'AttachmentRemoved',
          oldValue: 'screen.png',
          reason: 'Added by Ravi Requester',
        }),
      ),
    ).toMatchObject({
      icon: 'delete',
      title: 'File removed: screen.png',
      notes: ['Added by Ravi Requester'],
    });
  });

  it('says a reminder was sent', () => {
    expect(
      only(entry({ eventType: 'ReminderSent', reason: 'No decision after 2 working days' })),
    ).toMatchObject({
      icon: 'alarm',
      title: 'Reminder sent',
      notes: ['No decision after 2 working days'],
    });
  });

  it('shows an event it does not know by its reason, or else its type', () => {
    expect(only(entry({ eventType: 'Escalated', reason: 'Sent to the vendor' })).title).toBe(
      'Sent to the vendor',
    );
    expect(only(entry({ eventType: 'Escalated' })).title).toBe('Escalated');
  });
});
