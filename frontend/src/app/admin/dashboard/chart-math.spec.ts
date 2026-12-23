import { describe, expect, it } from 'vitest';
import {
  absoluteDelta,
  addDays,
  areaPath,
  formatDuration,
  inclusiveDays,
  linePath,
  longDate,
  niceScale,
  relativeDelta,
  shortDate,
} from './chart-math';

describe('niceScale', () => {
  it('rounds the top up to a clean number and counts up to it', () => {
    expect(niceScale(14)).toEqual({ top: 15, ticks: [0, 5, 10, 15] });
    expect(niceScale(3)).toEqual({ top: 3, ticks: [0, 1, 2, 3] });
    expect(niceScale(87)).toEqual({ top: 100, ticks: [0, 20, 40, 60, 80, 100] });
  });

  it('never steps by less than one request', () => {
    expect(niceScale(1)).toEqual({ top: 1, ticks: [0, 1] });
  });

  it('has a usable axis when there is nothing to show', () => {
    expect(niceScale(0)).toEqual({ top: 1, ticks: [0, 1] });
    expect(niceScale(Number.NaN)).toEqual({ top: 1, ticks: [0, 1] });
  });

  it('always reaches the largest value', () => {
    for (const max of [1, 2, 5, 9, 11, 49, 51, 99, 101, 1234]) {
      expect(niceScale(max).top).toBeGreaterThanOrEqual(max);
    }
  });
});

describe('paths', () => {
  const points = [
    { x: 0, y: 10 },
    { x: 10.04, y: 4.26 },
    { x: 20, y: 8 },
  ];

  it('draws a line through the points, to one decimal', () => {
    expect(linePath(points)).toBe('M0 10 L10 4.3 L20 8');
    expect(linePath([])).toBe('');
  });

  it('closes the area down to the baseline', () => {
    expect(areaPath(points, 30)).toBe('M0 10 L10 4.3 L20 8 L20 30 L0 30 Z');
    expect(areaPath([], 30)).toBe('');
  });
});

describe('relativeDelta', () => {
  it('shows the change as a percentage and says whether it is good news', () => {
    expect(relativeDelta(12, 10, 'higher')).toEqual({
      text: '+20%',
      direction: 'up',
      tone: 'good',
    });
    expect(relativeDelta(8, 10, 'higher')).toEqual({
      text: '−20%',
      direction: 'down',
      tone: 'bad',
    });
    expect(relativeDelta(8, 10, 'lower')).toEqual({
      text: '−20%',
      direction: 'down',
      tone: 'good',
    });
    expect(relativeDelta(12, 10, 'lower')).toEqual({ text: '+20%', direction: 'up', tone: 'bad' });
  });

  it('colours nothing when neither direction is better', () => {
    expect(relativeDelta(12, 10, 'neither')?.tone).toBe('neutral');
  });

  it('says there is no change instead of a plus or minus nought', () => {
    expect(relativeDelta(10, 10, 'higher')).toEqual({
      text: 'No change',
      direction: 'flat',
      tone: 'neutral',
    });
    expect(relativeDelta(1004, 1000, 'higher')?.text).toBe('No change');
  });

  it('has nothing to say without a figure before it, or without a figure now', () => {
    expect(relativeDelta(5, 0, 'higher')).toBeNull();
    expect(relativeDelta(5, null, 'higher')).toBeNull();
    expect(relativeDelta(null, 5, 'higher')).toBeNull();
  });
});

describe('absoluteDelta', () => {
  it('shows the difference in the figure’s own unit', () => {
    expect(absoluteDelta(94, 90, ' pts', 0, 'higher')).toEqual({
      text: '+4 pts',
      direction: 'up',
      tone: 'good',
    });
    expect(absoluteDelta(4.1, 4.5, '', 1, 'higher')).toEqual({
      text: '−0.4',
      direction: 'down',
      tone: 'bad',
    });
  });

  it('treats a difference that rounds to nothing as no change', () => {
    expect(absoluteDelta(4.51, 4.5, '', 1, 'higher')?.text).toBe('No change');
  });

  it('compares from zero, since zero is a real percentage', () => {
    expect(absoluteDelta(50, 0, ' pts', 0, 'higher')?.text).toBe('+50 pts');
  });

  it('has nothing to say when a figure is missing', () => {
    expect(absoluteDelta(null, 4, '', 1, 'higher')).toBeNull();
    expect(absoluteDelta(4, null, '', 1, 'higher')).toBeNull();
  });
});

describe('formatDuration', () => {
  it('reads short times in minutes and hours, long times in days', () => {
    expect(formatDuration(45)).toBe('45m');
    expect(formatDuration(378)).toBe('6h 18m');
    expect(formatDuration(47 * 60)).toBe('1d 23h');
    expect(formatDuration(52 * 60)).toBe('2d 4h');
    expect(formatDuration(72 * 60)).toBe('3d');
    expect(formatDuration(3 * 24 * 60 - 1)).toBe('2d 23h');
  });

  it('says n/a when nothing was resolved', () => {
    expect(formatDuration(null)).toBe('n/a');
  });
});

describe('dates', () => {
  it('words a calendar date without a time zone moving it', () => {
    expect(shortDate('2026-12-04')).toBe('4 Dec');
    expect(longDate('2026-01-31')).toBe('31 Jan 2026');
  });

  it('counts on the calendar', () => {
    expect(addDays('2026-12-30', 3)).toBe('2027-01-02');
    expect(addDays('2026-03-01', -1)).toBe('2026-02-28');
    expect(inclusiveDays('2026-12-04', '2026-12-10')).toBe(7);
    expect(inclusiveDays('2026-12-04', '2026-12-04')).toBe(1);
  });
});
