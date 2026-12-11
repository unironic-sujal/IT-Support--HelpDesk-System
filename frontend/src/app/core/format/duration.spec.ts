import { describe, expect, it } from 'vitest';
import { formatSlaShort, formatSlaTarget } from './duration';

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
