import { describe, expect, it } from 'vitest';
import { RequestComment } from '../../core/api/requests.models';
import { ThreadEntry, buildThread } from './conversation-thread';

/** A moment on 23 December 2026 in the local time zone, so the tests do not depend on where they run. */
const at = (hour: number, minute = 0, day = 23): string =>
  new Date(2026, 11, day, hour, minute).toISOString();

const comment = (id: number, over: Partial<RequestComment> = {}): RequestComment => ({
  id,
  authorId: 1,
  authorName: 'Ravi Requester',
  authorRole: 'Requester',
  body: `Message ${id}`,
  isInternal: false,
  createdAt: at(12),
  kind: 'Reply',
  holdReason: null,
  ...over,
});

const now = new Date(2026, 11, 23, 18, 0);
const shape = (entries: ThreadEntry[]) =>
  entries.map((entry) =>
    entry.type === 'day'
      ? `day:${entry.label}`
      : entry.type === 'event'
        ? `event:${entry.comment.id}`
        : `message:${entry.comment.id}${entry.first ? ':first' : ''}${entry.last ? ':last' : ''}`,
  );

describe('buildThread', () => {
  it('is empty when nobody has written', () => {
    expect(buildThread([], 1, now)).toEqual([]);
  });

  it('puts a divider before the first message and names today and yesterday', () => {
    const thread = buildThread(
      [comment(1, { createdAt: at(9, 0, 22) }), comment(2, { createdAt: at(9, 0, 23) })],
      1,
      now,
    );

    expect(shape(thread)).toEqual([
      'day:Yesterday',
      'message:1:first:last',
      'day:Today',
      'message:2:first:last',
    ]);
  });

  it('names an older day with its weekday, and adds the year only when it is not this year', () => {
    const thread = buildThread(
      [
        comment(1, { createdAt: at(9, 0, 18) }),
        comment(2, { createdAt: new Date(2025, 2, 3, 9).toISOString() }),
      ].reverse(),
      1,
      now,
    );

    expect(shape(thread).filter((item) => item.startsWith('day:'))).toEqual([
      'day:Mon 3 Mar 2025',
      'day:Fri 18 Dec',
    ]);
  });

  it('groups one person’s replies that are close together, with the name on the first and the tail on the last', () => {
    const thread = buildThread(
      [
        comment(1, { createdAt: at(12, 0) }),
        comment(2, { createdAt: at(12, 3) }),
        comment(3, { createdAt: at(12, 6) }),
      ],
      9,
      now,
    );

    expect(shape(thread)).toEqual(['day:Today', 'message:1:first', 'message:2', 'message:3:last']);
  });

  it('starts a new run when the pause is longer than five minutes, or when somebody else writes in between', () => {
    const slow = buildThread(
      [comment(1, { createdAt: at(12, 0) }), comment(2, { createdAt: at(12, 6) })],
      9,
      now,
    );
    expect(shape(slow)).toEqual(['day:Today', 'message:1:first:last', 'message:2:first:last']);

    const answered = buildThread(
      [
        comment(1, { createdAt: at(12, 0) }),
        comment(2, { authorId: 2, createdAt: at(12, 1) }),
        comment(3, { createdAt: at(12, 2) }),
      ],
      9,
      now,
    );
    expect(shape(answered)).toEqual([
      'day:Today',
      'message:1:first:last',
      'message:2:first:last',
      'message:3:first:last',
    ]);
  });

  it('never groups an internal note, so its label is never left off, and never joins a reply to the note before it', () => {
    const thread = buildThread(
      [
        comment(1, { authorId: 2, createdAt: at(12, 0) }),
        comment(2, { authorId: 2, isInternal: true, createdAt: at(12, 1) }),
        comment(3, { authorId: 2, isInternal: true, createdAt: at(12, 2) }),
        comment(4, { authorId: 2, createdAt: at(12, 3) }),
      ],
      9,
      now,
    );

    expect(shape(thread)).toEqual([
      'day:Today',
      'message:1:first:last',
      'message:2:first:last',
      'message:3:first:last',
      'message:4:first:last',
    ]);
  });

  it('shows a hold, a resolution, a rejection, an approval and a reopening as events that break a run', () => {
    const thread = buildThread(
      [
        comment(1, { authorId: 2, createdAt: at(12, 0) }),
        comment(2, {
          authorId: 2,
          kind: 'OnHold',
          holdReason: 'Information',
          createdAt: at(12, 1),
        }),
        comment(3, { authorId: 2, createdAt: at(12, 2) }),
        comment(4, { authorId: 2, kind: 'Resolution', createdAt: at(12, 3) }),
        comment(5, { authorId: 3, kind: 'Rejection', createdAt: at(12, 4) }),
        comment(6, { authorId: 3, kind: 'Approval', createdAt: at(12, 5) }),
        comment(7, { authorId: 3, kind: 'Reopening', createdAt: at(12, 6) }),
      ],
      9,
      now,
    );

    expect(shape(thread)).toEqual([
      'day:Today',
      'message:1:first:last',
      'event:2',
      'message:3:first:last',
      'event:4',
      'event:5',
      'event:6',
      'event:7',
    ]);
  });

  it('does not join messages across midnight', () => {
    const thread = buildThread(
      [comment(1, { createdAt: at(23, 58, 22) }), comment(2, { createdAt: at(0, 1, 23) })],
      9,
      now,
    );

    expect(shape(thread)).toEqual([
      'day:Yesterday',
      'message:1:first:last',
      'day:Today',
      'message:2:first:last',
    ]);
  });

  it('marks what the viewer wrote as theirs, and nothing when nobody is signed in', () => {
    const comments = [
      comment(1, { authorId: 5 }),
      comment(2, { authorId: 6, createdAt: at(12, 30) }),
    ];

    const mine = (viewer: number | null) =>
      buildThread(comments, viewer, now).flatMap((entry) =>
        entry.type === 'message' ? [entry.mine] : [],
      );

    expect(mine(5)).toEqual([true, false]);
    expect(mine(null)).toEqual([false, false]);
  });

  it('gives every entry a key that does not change when a message is added after it', () => {
    const before = buildThread([comment(1)], 9, now).map((entry) => entry.key);
    const after = buildThread([comment(1), comment(2, { createdAt: at(13) })], 9, now).map(
      (entry) => entry.key,
    );

    expect(after.slice(0, before.length)).toEqual(before);
    expect(new Set(after).size).toBe(after.length);
  });
});
