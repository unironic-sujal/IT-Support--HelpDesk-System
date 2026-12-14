import { formatMinutes } from '../../core/format/duration';

export interface Point {
  x: number;
  y: number;
}

/** A top for the value axis and the ticks up to it, in steps of 1, 2, 5 or 10 times a power of ten, never less than a whole request. */
export function niceScale(max: number, wanted = 5): { top: number; ticks: number[] } {
  if (!Number.isFinite(max) || max <= 0) {
    return { top: 1, ticks: [0, 1] };
  }

  const raw = max / wanted;
  const magnitude = 10 ** Math.floor(Math.log10(raw));
  const residual = raw / magnitude;
  const factor = residual <= 1 ? 1 : residual <= 2 ? 2 : residual <= 5 ? 5 : 10;
  const step = Math.max(1, factor * magnitude);
  const top = Math.ceil(max / step) * step;

  const ticks: number[] = [];
  for (let value = 0; value <= top; value += step) {
    ticks.push(value);
  }

  return { top, ticks };
}

const round = (value: number) => Math.round(value * 10) / 10;

/** "M x y L x y ...", the line through the points in order. */
export function linePath(points: Point[]): string {
  return points
    .map((point, index) => `${index === 0 ? 'M' : 'L'}${round(point.x)} ${round(point.y)}`)
    .join(' ');
}

/** The same line closed down to the baseline, for the wash under it. */
export function areaPath(points: Point[], baseline: number): string {
  if (points.length === 0) {
    return '';
  }

  const first = points[0];
  const last = points[points.length - 1];
  return `${linePath(points)} L${round(last.x)} ${round(baseline)} L${round(first.x)} ${round(baseline)} Z`;
}

export type DeltaTone = 'good' | 'bad' | 'neutral';
export type DeltaDirection = 'up' | 'down' | 'flat';

/** How a figure moved against the stretch before it. The text always says so in words, the tone only colours it. */
export interface Delta {
  text: string;
  direction: DeltaDirection;
  tone: DeltaTone;
}

/** Which way is good news for a figure: more of it, less of it, or neither. */
export type Better = 'higher' | 'lower' | 'neither';

function toneOf(direction: DeltaDirection, better: Better): DeltaTone {
  if (direction === 'flat' || better === 'neither') {
    return 'neutral';
  }

  return (direction === 'up') === (better === 'higher') ? 'good' : 'bad';
}

function directionOf(difference: number): DeltaDirection {
  return difference > 0 ? 'up' : difference < 0 ? 'down' : 'flat';
}

/** The change as a percentage of the earlier figure. Null when there was nothing before to compare with. */
export function relativeDelta(
  current: number | null,
  previous: number | null,
  better: Better,
): Delta | null {
  if (current === null || previous === null || previous <= 0) {
    return null;
  }

  const percent = Math.round(((current - previous) / previous) * 100);
  const direction = directionOf(percent);
  return {
    text:
      direction === 'flat' ? 'No change' : `${direction === 'up' ? '+' : '−'}${Math.abs(percent)}%`,
    direction,
    tone: toneOf(direction, better),
  };
}

/** The change as a difference in the figure's own unit, such as points of a percentage. Null when either figure is missing. */
export function absoluteDelta(
  current: number | null,
  previous: number | null,
  unit: string,
  decimals: number,
  better: Better,
): Delta | null {
  if (current === null || previous === null) {
    return null;
  }

  const factor = 10 ** decimals;
  const difference = Math.round((current - previous) * factor) / factor;
  const direction = directionOf(difference);
  return {
    text:
      direction === 'flat'
        ? 'No change'
        : `${direction === 'up' ? '+' : '−'}${Math.abs(difference).toFixed(decimals)}${unit}`,
    direction,
    tone: toneOf(direction, better),
  };
}

/** "45m", "6h 18m", "2d 4h": a length of time at the size that is easy to read. */
export function formatDuration(minutes: number | null): string {
  if (minutes === null) {
    return 'n/a';
  }

  const total = Math.max(0, Math.round(minutes));
  if (total < 48 * 60) {
    return formatMinutes(total);
  }

  const days = Math.floor(total / 1440);
  const hours = Math.round((total % 1440) / 60);
  return hours === 0 ? `${days}d` : `${days}d ${hours}h`;
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** "2026-12-04" as "4 Dec", without the time zone ever moving the day. */
export function shortDate(iso: string): string {
  const [, month, day] = iso.split('-').map(Number);
  return `${day} ${MONTHS[month - 1]}`;
}

/** "2026-12-04" as "4 Dec 2026". */
export function longDate(iso: string): string {
  return `${shortDate(iso)} ${iso.slice(0, 4)}`;
}

/** The date a number of days after another, as "2026-12-10", counted on the calendar in UTC. */
export function addDays(iso: string, days: number): string {
  const date = new Date(`${iso}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
}

/** Whole days from one date to another, both included: the same day twice is 1. */
export function inclusiveDays(from: string, to: string): number {
  return (
    Math.round((Date.parse(`${to}T00:00:00Z`) - Date.parse(`${from}T00:00:00Z`)) / 86_400_000) + 1
  );
}
