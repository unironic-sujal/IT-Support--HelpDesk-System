import { HistoryEntry } from '../../core/api/requests.models';
import { dayKey, dayLabel, formatDate } from '../../core/format/day';
import { formatElapsed } from '../../core/format/duration';
import { IconName } from '../../shared/ui/icon-names';

/** The colour of an item's icon: what kind of moment it was. */
export type HistoryTone = 'neutral' | 'primary' | 'info' | 'success' | 'warning' | 'error';

export interface HistoryItem {
  id: number;
  icon: IconName;
  tone: HistoryTone;
  /** What happened, in a few words. */
  title: string;
  /** Lines under the title: the reason, what it was before, how long a hold lasted. */
  notes: string[];
  actor: string;
  /** The system did it, nobody on the team. */
  automatic: boolean;
  /** When it happened. */
  at: string;
}

export interface HistoryGroup {
  key: string;
  /** "Today", "Yesterday", "Fri 18 Dec". */
  label: string;
  items: HistoryItem[];
}

type Look = Pick<HistoryItem, 'icon' | 'tone' | 'title' | 'notes'>;

const BLOCKED = 'BlockedWaitingForApproval';

const STATUS_WORDS: Record<string, string> = {
  New: 'New',
  InProgress: 'In Progress',
  Resolved: 'Resolved',
  [BLOCKED]: 'On hold',
};

/** Why a request is on hold. "Approval" does not say who approves: a manager decides some, an Admin others. */
const HOLD_WORDS: Record<string, string> = {
  Information: 'Waiting for information from the requester',
  ThirdParty: 'Waiting for a third party',
  Approval: 'Waiting for approval',
};

/** The reasons the system writes itself, in words. Anything else is shown as it was written. */
const SYSTEM_REASONS: Record<string, string> = {
  Approved: 'After approval',
  'Approved request assigned': 'Approved request, now assigned',
};

const PRIORITY_RANK: Record<string, number> = { Low: 1, Medium: 2, High: 3, Critical: 4 };

/**
 * Turns the history the API sends (oldest first) into what the screen shows: newest first, grouped by day, each entry in
 * words with an icon, and a hold that ended says how long it lasted. Nothing is left out: the history is the record.
 */
export function buildHistory(
  entries: readonly HistoryEntry[],
  now: Date = new Date(),
): HistoryGroup[] {
  const items: HistoryItem[] = [];
  let heldSince: number | null = null;

  for (const entry of entries) {
    const at = Date.parse(entry.createdAt);
    let heldFor: string | null = null;

    if (entry.eventType === 'StatusChanged') {
      if (entry.oldValue === BLOCKED && heldSince !== null) {
        heldFor = formatElapsed(at - heldSince);
      }
      heldSince = entry.newValue === BLOCKED ? at : entry.oldValue === BLOCKED ? null : heldSince;
    }

    items.push({
      id: entry.id,
      ...describe(entry, heldFor),
      actor: entry.actorName,
      automatic: entry.actorName === 'System',
      at: entry.createdAt,
    });
  }

  const groups: HistoryGroup[] = [];
  for (const item of items.reverse()) {
    const day = new Date(item.at);
    const key = dayKey(day);
    const last = groups.at(-1);
    if (last?.key === key) {
      last.items.push(item);
    } else {
      groups.push({ key, label: dayLabel(day, now), items: [item] });
    }
  }

  return groups;
}

function describe(entry: HistoryEntry, heldFor: string | null): Look {
  const reason = entry.reason;
  const notes = (...lines: (string | null | undefined)[]) =>
    lines.filter((line): line is string => !!line);

  switch (entry.eventType) {
    case 'Created':
      return { icon: 'add', tone: 'primary', title: 'Request created', notes: [] };
    case 'StatusChanged':
      return describeStatus(entry, heldFor);
    case 'PriorityChanged': {
      const from = PRIORITY_RANK[entry.oldValue ?? ''];
      const to = PRIORITY_RANK[entry.newValue ?? ''];
      if (!from || !to || from === to) {
        return {
          icon: 'sync_alt',
          tone: 'neutral',
          title: `Priority changed: ${entry.oldValue ?? 'unknown'} to ${entry.newValue ?? 'unknown'}`,
          notes: notes(reason),
        };
      }

      const raised = to > from;
      return {
        icon: raised ? 'arrow_upward' : 'arrow_downward',
        tone: raised ? 'warning' : 'neutral',
        title: `Priority ${raised ? 'raised' : 'lowered'} to ${entry.newValue}`,
        notes: notes(`Was ${entry.oldValue}`, reason),
      };
    }
    case 'Assigned':
      return {
        icon: 'assignment_ind',
        tone: 'primary',
        title: !entry.newValue
          ? 'Assignee removed'
          : entry.oldValue
            ? `Reassigned from ${entry.oldValue} to ${entry.newValue}`
            : `Assigned to ${entry.newValue}`,
        notes: notes(reason),
      };
    case 'ReassignAsked':
      return { icon: 'sync_alt', tone: 'info', title: 'Asked to reassign', notes: notes(reason) };
    case 'ReassignDeclined':
      return {
        icon: 'sync_alt',
        tone: 'neutral',
        title: 'Stays with the Assignee',
        notes: notes(reason),
      };
    case 'ReassignWithdrawn':
      return { icon: 'sync_alt', tone: 'neutral', title: 'No longer asks to reassign', notes: [] };
    case 'ApprovalRequested':
      return {
        icon: 'pending_actions',
        tone: 'primary',
        title: entry.newValue ? `Approval requested from ${entry.newValue}` : 'Approval requested',
        notes: notes(reason),
      };
    case 'Approved':
      return { icon: 'check_circle', tone: 'success', title: 'Approved', notes: notes(reason) };
    case 'Rejected':
      return { icon: 'cancel', tone: 'error', title: 'Rejected', notes: notes(reason) };
    case 'Reopened':
      return { icon: 'refresh', tone: 'info', title: 'Request reopened', notes: notes(reason) };
    case 'ReminderSent':
      return { icon: 'alarm', tone: 'neutral', title: 'Reminder sent', notes: notes(reason) };
    case 'VpnExpirySet': {
      const date = entry.newValue ? formatDate(entry.newValue) : '';
      return {
        icon: 'vpn_lock',
        tone: 'neutral',
        title: date ? `VPN access ends ${date}` : 'VPN expiry date set',
        notes: [],
      };
    }
    case 'Rated':
      return {
        icon: 'check',
        tone: 'neutral',
        title: entry.oldValue
          ? `Rating changed: ${entry.oldValue} to ${entry.newValue} of 5`
          : `Rated ${entry.newValue} of 5`,
        notes: notes(reason),
      };
    case 'AttachmentAdded':
      return {
        icon: 'attach_file',
        tone: 'neutral',
        title: `File added: ${entry.newValue ?? 'unknown'}`,
        notes: [],
      };
    case 'AttachmentRemoved':
      return {
        icon: 'delete',
        tone: 'neutral',
        title: `File removed: ${entry.oldValue ?? 'unknown'}`,
        notes: notes(reason),
      };
    default:
      return { icon: 'info', tone: 'neutral', title: reason ?? entry.eventType, notes: [] };
  }
}

function describeStatus(entry: HistoryEntry, heldFor: string | null): Look {
  const from = entry.oldValue;
  const to = entry.newValue;
  const reason = entry.reason;
  const why = reason ? (HOLD_WORDS[reason] ?? SYSTEM_REASONS[reason] ?? reason) : null;
  const held = from === BLOCKED && heldFor ? `On hold for ${heldFor}` : null;
  const notes = (...lines: (string | null)[]) => lines.filter((line): line is string => !!line);

  switch (to) {
    case BLOCKED:
      return { icon: 'pause_circle', tone: 'warning', title: 'Put on hold', notes: notes(why) };
    case 'InProgress':
      return from === BLOCKED
        ? { icon: 'bolt', tone: 'info', title: 'Work resumed', notes: notes(why, held) }
        : { icon: 'bolt', tone: 'info', title: 'Work started', notes: notes(why) };
    case 'Resolved':
      return reason === 'Rejected by the approver'
        ? { icon: 'cancel', tone: 'error', title: 'Closed: rejected by the approver', notes: [] }
        : { icon: 'task_alt', tone: 'success', title: 'Resolved', notes: notes(why) };
    case 'New':
      return {
        icon: 'inbox',
        tone: 'info',
        title: from === BLOCKED ? 'Back in the queue' : 'Request received',
        notes: notes(reason === 'Approved' ? 'Approved, waiting for an Assignee' : why, held),
      };
    default:
      return {
        icon: 'sync_alt',
        tone: 'neutral',
        title: `Status changed: ${STATUS_WORDS[from ?? ''] ?? 'unknown'} to ${STATUS_WORDS[to ?? ''] ?? 'unknown'}`,
        notes: notes(why),
      };
  }
}
