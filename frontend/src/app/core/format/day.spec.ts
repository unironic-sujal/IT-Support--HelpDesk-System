import { describe, expect, it } from 'vitest';
import { dayKey, dayLabel, formatDate } from './day';

const now = new Date(2026, 11, 23, 18, 0);

describe('dayKey', () => {
  it('is the same for two moments on one day and different on the next', () => {
    expect(dayKey(new Date(2026, 11, 23, 0, 1))).toBe(dayKey(new Date(2026, 11, 23, 23, 59)));
    expect(dayKey(new Date(2026, 11, 23, 23, 59))).not.toBe(dayKey(new Date(2026, 11, 24, 0, 0)));
  });
});

describe('dayLabel', () => {
  it('says Today and Yesterday', () => {
    expect(dayLabel(new Date(2026, 11, 23, 9), now)).toBe('Today');
    expect(dayLabel(new Date(2026, 11, 22, 23, 59), now)).toBe('Yesterday');
  });

  it('says Yesterday across a month and a year boundary', () => {
    expect(dayLabel(new Date(2026, 11, 31, 20), new Date(2027, 0, 1, 8))).toBe('Yesterday');
    expect(dayLabel(new Date(2026, 10, 30, 20), new Date(2026, 11, 1, 8))).toBe('Yesterday');
  });

  it('names an older day with its weekday, and adds the year only when it is not this year', () => {
    expect(dayLabel(new Date(2026, 11, 18, 9), now)).toBe('Fri 18 Dec');
    expect(dayLabel(new Date(2025, 2, 3, 9), now)).toBe('Mon 3 Mar 2025');
  });
});

describe('formatDate', () => {
  it('writes a date from a date or a timestamp', () => {
    expect(formatDate('2027-02-28')).toBe('28 Feb 2027');
    expect(formatDate('2026-12-03T09:00:00Z')).toBe('3 Dec 2026');
  });

  it('gives nothing for text that is not a date', () => {
    expect(formatDate('soon')).toBe('');
    expect(formatDate('2026-13-01')).toBe('');
    expect(formatDate('')).toBe('');
  });
});
