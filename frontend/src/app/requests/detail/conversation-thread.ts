import { RequestComment } from '../../core/api/requests.models';

/** Replies from one person this close together read as one run: the name is shown once and the bubbles sit close. */
const RUN_WITHIN_MS = 5 * 60_000;

const WEEKDAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

export interface DayEntry {
  type: 'day';
  key: string;
  label: string;
}

/** A change of status that came with words: a hold, a resolution or a rejection. */
export interface EventEntry {
  type: 'event';
  key: string;
  comment: RequestComment;
  mine: boolean;
}

export interface MessageEntry {
  type: 'message';
  key: string;
  comment: RequestComment;
  /** Written by the person looking at the screen. */
  mine: boolean;
  /** The first of a run: it carries the name. */
  first: boolean;
  /** The last of a run: it gets the tail of the bubble. */
  last: boolean;
}

export type ThreadEntry = DayEntry | EventEntry | MessageEntry;

/**
 * Turns the comments (oldest first) into what the conversation shows: a divider when the day changes, a card for each
 * status change that came with words, and the replies grouped in runs by author. An internal note always stands alone,
 * so its "Internal note" label is never left off.
 */
export function buildThread(
  comments: readonly RequestComment[],
  viewerId: number | null,
  now: Date = new Date(),
): ThreadEntry[] {
  const entries: ThreadEntry[] = [];
  let day = '';
  let run: MessageEntry | null = null;

  for (const comment of comments) {
    const at = new Date(comment.createdAt);
    const thisDay = dayKey(at);
    if (thisDay !== day) {
      day = thisDay;
      run = null;
      entries.push({ type: 'day', key: `day-${thisDay}`, label: dayLabel(at, now) });
    }

    const mine = viewerId !== null && comment.authorId === viewerId;

    if (comment.kind !== 'Reply') {
      run = null;
      entries.push({ type: 'event', key: `comment-${comment.id}`, comment, mine });
      continue;
    }

    const continues =
      run !== null &&
      !comment.isInternal &&
      run.comment.authorId === comment.authorId &&
      at.getTime() - new Date(run.comment.createdAt).getTime() <= RUN_WITHIN_MS;

    if (continues && run) {
      run.last = false;
    }

    const entry: MessageEntry = {
      type: 'message',
      key: `comment-${comment.id}`,
      comment,
      mine,
      first: !continues,
      last: true,
    };
    entries.push(entry);
    run = comment.isInternal ? null : entry;
  }

  return entries;
}

function dayKey(date: Date): string {
  return `${date.getFullYear()}-${date.getMonth() + 1}-${date.getDate()}`;
}

function dayLabel(date: Date, now: Date): string {
  if (dayKey(date) === dayKey(now)) {
    return 'Today';
  }

  const yesterday = new Date(now.getFullYear(), now.getMonth(), now.getDate() - 1);
  if (dayKey(date) === dayKey(yesterday)) {
    return 'Yesterday';
  }

  const label = `${WEEKDAYS[date.getDay()]} ${date.getDate()} ${MONTHS[date.getMonth()]}`;
  return date.getFullYear() === now.getFullYear() ? label : `${label} ${date.getFullYear()}`;
}
