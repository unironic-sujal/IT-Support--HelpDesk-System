/** "24 hours", "4 hours", "90 minutes": an SLA target in the words people use. */
export function formatSlaTarget(minutes: number): string {
  if (minutes >= 60 && minutes % 60 === 0) {
    const hours = minutes / 60;
    return hours === 1 ? '1 hour' : `${hours} hours`;
  }

  return minutes === 1 ? '1 minute' : `${minutes} minutes`;
}

/** "24h", "8h", "90m": the short form used next to a priority. */
export function formatSlaShort(minutes: number): string {
  if (minutes >= 60 && minutes % 60 === 0) {
    return `${minutes / 60}h`;
  }

  return `${minutes}m`;
}

/** "1h 15m", "45m", "14h 05m": minutes as the SLA lines show them. */
export function formatMinutes(totalMinutes: number): string {
  const minutes = Math.max(0, Math.round(totalMinutes));
  const hours = Math.floor(minutes / 60);
  const rest = minutes % 60;

  if (hours === 0) {
    return `${rest}m`;
  }

  return `${hours}h ${String(rest).padStart(2, '0')}m`;
}
