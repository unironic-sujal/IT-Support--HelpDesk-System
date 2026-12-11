import { RequestStatus, Sla } from '../api/requests.models';
import { formatMinutes } from './duration';

export type SlaTone = 'ok' | 'risk' | 'late' | 'idle';

export interface SlaView {
  /** "At risk · 1h 15m left" */
  text: string;
  /** Just the state, for a badge: "At risk (84%)" */
  badge: string;
  tone: SlaTone;
  /** Share of the target used, 0 to 100, for the progress bar. */
  percent: number;
  /** "1h 15m left", "2h 05m over", "Paused at 3h 20m used" */
  detail: string;
}

/**
 * Words for the SLA clock (US-14.4 AC5). While the clock runs, the time left is worked out from the due time and
 * the current time, so it keeps counting down between loads. A paused or stopped clock does not move.
 */
export function slaView(sla: Sla, status: RequestStatus, nowMs: number): SlaView {
  const running = sla.state === 'OnTrack' || sla.state === 'AtRisk' || sla.state === 'Overdue';
  const remaining = running && sla.dueAt ? Math.floor((new Date(sla.dueAt).getTime() - nowMs) / 60_000) : sla.remainingMinutes;
  const used = sla.targetMinutes - remaining;
  const percent = Math.min(100, Math.max(0, Math.round((used / sla.targetMinutes) * 100)));

  let state = sla.state;
  if (running) {
    state = remaining <= 0 ? 'Overdue' : percent >= 80 ? 'AtRisk' : 'OnTrack';
  }

  const left = remaining >= 0 ? `${formatMinutes(remaining)} left` : `${formatMinutes(-remaining)} over`;

  switch (state) {
    case 'OnTrack':
      return { text: `On track · ${left}`, badge: `On track (${percent}%)`, tone: 'ok', percent, detail: left };
    case 'AtRisk':
      return { text: `At risk · ${left}`, badge: `At risk (${percent}%)`, tone: 'risk', percent, detail: left };
    case 'Overdue':
      return { text: `Overdue · ${left}`, badge: 'Overdue', tone: 'late', percent: 100, detail: left };
    case 'Paused':
      return {
        text: `Paused · ${left}`,
        badge: 'Paused',
        tone: 'idle',
        percent,
        detail: status === 'BlockedWaitingForApproval' ? `${left} when it resumes` : left,
      };
    case 'Met':
      return { text: 'Resolved within SLA', badge: 'Met', tone: 'ok', percent, detail: `Used ${formatMinutes(sla.usedMinutes)} of ${formatMinutes(sla.targetMinutes)}` };
    case 'Breached':
      return { text: 'Resolved after SLA', badge: 'Breached', tone: 'late', percent: 100, detail: `Used ${formatMinutes(sla.usedMinutes)} of ${formatMinutes(sla.targetMinutes)}` };
  }
}
