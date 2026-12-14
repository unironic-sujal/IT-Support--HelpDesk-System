const MINUTE = 60_000;
const HOUR = 60 * MINUTE;
const DAY = 24 * HOUR;

/**
 * "just now", "5 min ago", "3 h ago", "yesterday", "4 d ago", then the date. The clock is a parameter so the text can
 * be tested and so a screen decides when it is worth recomputing.
 */
export function relativeTime(iso: string, now: number): string {
  const then = new Date(iso).getTime();
  if (Number.isNaN(then)) {
    return '';
  }

  const age = Math.max(0, now - then);
  if (age < MINUTE) {
    return 'just now';
  }
  if (age < HOUR) {
    return `${Math.floor(age / MINUTE)} min ago`;
  }
  if (age < DAY) {
    return `${Math.floor(age / HOUR)} h ago`;
  }
  if (age < 2 * DAY) {
    return 'yesterday';
  }
  if (age < 7 * DAY) {
    return `${Math.floor(age / DAY)} d ago`;
  }

  return new Date(then).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: new Date(then).getFullYear() === new Date(now).getFullYear() ? undefined : 'numeric' });
}
