import { describe, expect, it } from 'vitest';
import { relativeTime } from './relative-time';

const now = new Date('2026-12-13T12:00:00Z').getTime();
const ago = (ms: number) => new Date(now - ms).toISOString();

describe('relativeTime', () => {
  it('says "just now" for the last minute, and for a time slightly ahead of this computer clock', () => {
    expect(relativeTime(ago(20_000), now)).toBe('just now');
    expect(relativeTime(ago(-5_000), now)).toBe('just now');
  });

  it('counts minutes, hours and days', () => {
    expect(relativeTime(ago(60_000), now)).toBe('1 min ago');
    expect(relativeTime(ago(59 * 60_000), now)).toBe('59 min ago');
    expect(relativeTime(ago(3 * 3_600_000), now)).toBe('3 h ago');
    expect(relativeTime(ago(30 * 3_600_000), now)).toBe('yesterday');
    expect(relativeTime(ago(4 * 86_400_000), now)).toBe('4 d ago');
  });

  it('gives the date after a week, with the year only when it is another year', () => {
    expect(relativeTime('2026-11-20T09:00:00Z', now)).toBe('20 Nov');
    expect(relativeTime('2025-11-20T09:00:00Z', now)).toBe('20 Nov 2025');
  });

  it('shows nothing for text that is not a date', () => {
    expect(relativeTime('later', now)).toBe('');
  });
});
