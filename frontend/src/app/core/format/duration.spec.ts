import { describe, expect, it } from 'vitest';
import { formatMinutes, formatSlaShort, formatSlaTarget } from './duration';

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

describe('formatMinutes', () => {
  it('writes hours and zero-padded minutes', () => {
    expect(formatMinutes(75)).toBe('1h 15m');
    expect(formatMinutes(845)).toBe('14h 05m');
    expect(formatMinutes(45)).toBe('45m');
    expect(formatMinutes(0)).toBe('0m');
    expect(formatMinutes(-5)).toBe('0m');
  });
});
