import { describe, expect, it } from 'vitest';
import { formatElapsed, formatMinutes, formatSlaShort, formatSlaTarget } from './duration';

describe('SLA target formatting', () => {
  it('uses whole hours when it can', () => {
    expect(formatSlaTarget(240)).toBe('4 hours');
    expect(formatSlaTarget(1440)).toBe('24 hours');
    expect(formatSlaTarget(60)).toBe('1 hour');
    expect(formatSlaShort(480)).toBe('8h');
  });

  it('falls back to minutes', () => {
    expect(formatSlaTarget(90)).toBe('90 minutes');
    expect(formatSlaTarget(1)).toBe('1 minute');
    expect(formatSlaShort(45)).toBe('45m');
  });
});

describe('past 24 hours', () => {
  it('says a target in days, and leaves 24 hours as it is', () => {
    expect(formatSlaTarget(4320)).toBe('3 days');
    expect(formatSlaShort(4320)).toBe('3d');
    expect(formatSlaShort(1440)).toBe('24h');
    expect(formatSlaShort(36 * 60)).toBe('1d 12h');
  });

  it('says a length of time in days and hours, from the first minute after 24 hours', () => {
    expect(formatMinutes(1439)).toBe('23h 59m');
    expect(formatMinutes(1440)).toBe('24h 00m');
    expect(formatMinutes(1441)).toBe('1d');
    expect(formatMinutes(1500)).toBe('1d 1h');
    expect(formatMinutes(110 * 60 + 20)).toBe('4d 14h');
    expect(formatMinutes(2879)).toBe('1d 23h');
  });
});

describe('formatMinutes', () => {
  it('writes hours and zero-padded minutes', () => {
    expect(formatMinutes(75)).toBe('1h 15m');
    expect(formatMinutes(845)).toBe('14h 05m');
    expect(formatMinutes(45)).toBe('45m');
    expect(formatMinutes(0)).toBe('0m');
    expect(formatMinutes(-5)).toBe('0m');
  });
});

describe('formatElapsed', () => {
  const minute = 60_000;

  it('says under a minute for anything shorter, and never goes negative', () => {
    expect(formatElapsed(0)).toBe('under a minute');
    expect(formatElapsed(59_999)).toBe('under a minute');
    expect(formatElapsed(-5 * minute)).toBe('under a minute');
  });

  it('writes minutes, then hours with the minutes left over, then days with the hours left over', () => {
    expect(formatElapsed(5 * minute)).toBe('5 min');
    expect(formatElapsed(59 * minute)).toBe('59 min');
    expect(formatElapsed(60 * minute)).toBe('1 h');
    expect(formatElapsed(130 * minute)).toBe('2 h 10 min');
    expect(formatElapsed(23 * 60 * minute + 59 * minute)).toBe('23 h 59 min');
    expect(formatElapsed(24 * 60 * minute)).toBe('1 d');
    expect(formatElapsed((27 * 60 + 40) * minute)).toBe('1 d 3 h');
    expect(formatElapsed(3 * 24 * 60 * minute)).toBe('3 d');
  });
});
