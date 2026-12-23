const DAY = 24 * 60;

/** "4 hours", "24 hours", "3 days", "90 minutes": an SLA target in the words people use. Past 24 hours, whole days are said as days. */
export function formatSlaTarget(minutes: number): string {
  if (minutes > DAY && minutes % DAY === 0) {
    return `${minutes / DAY} days`;
  }

  if (minutes >= 60 && minutes % 60 === 0) {
    const hours = minutes / 60;
    return hours === 1 ? '1 hour' : `${hours} hours`;
  }

  return minutes === 1 ? '1 minute' : `${minutes} minutes`;
}

/** "8h", "24h", "3d", "90m": the short form used next to a priority. */
export function formatSlaShort(minutes: number): string {
  if (minutes > DAY && minutes % 60 === 0) {
    return formatMinutes(minutes);
  }

  if (minutes >= 60 && minutes % 60 === 0) {
    return `${minutes / 60}h`;
  }

  return `${minutes}m`;
}

/**
 * "1h 15m", "45m", "14h 05m", "4d 14h": a length of time as the SLA lines show it. Past 24 hours it is said in days and hours, because
 * nobody can picture 110 hours, and the minutes are dropped. Hours are cut and not rounded, so "1d 24h" can never appear.
 */
export function formatMinutes(totalMinutes: number): string {
  const minutes = Math.max(0, Math.round(totalMinutes));
  const hours = Math.floor(minutes / 60);
  const rest = minutes % 60;

  if (minutes > DAY) {
    const days = Math.floor(hours / 24);
    return hours % 24 === 0 ? `${days}d` : `${days}d ${hours % 24}h`;
  }

  if (hours === 0) {
    return `${rest}m`;
  }

  return `${hours}h ${String(rest).padStart(2, '0')}m`;
}

/**
 * "under a minute", "5 min", "2 h 10 min", "1 d 3 h": how long something lasted, as the history says it. Minutes are dropped
 * once there are days, because nobody needs them then.
 */
export function formatElapsed(milliseconds: number): string {
  const minutes = Math.floor(Math.max(0, milliseconds) / 60_000);
  if (minutes < 1) {
    return 'under a minute';
  }

  if (minutes < 60) {
    return `${minutes} min`;
  }

  const hours = Math.floor(minutes / 60);
  if (hours < 24) {
    return minutes % 60 === 0 ? `${hours} h` : `${hours} h ${minutes % 60} min`;
  }

  const days = Math.floor(hours / 24);
  return hours % 24 === 0 ? `${days} d` : `${days} d ${hours % 24} h`;
}
