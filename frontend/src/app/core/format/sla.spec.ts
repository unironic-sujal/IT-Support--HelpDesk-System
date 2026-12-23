import { describe, expect, it } from 'vitest';
import { Sla } from '../api/requests.models';
import { slaView } from './sla';

const NOW = new Date('2026-12-01T12:00:00Z').getTime();

function sla(over: Partial<Sla>): Sla {
  return { state: 'OnTrack', dueAt: null, targetMinutes: 480, usedMinutes: 0, remainingMinutes: 480, ...over };
}

describe('slaView', () => {
  it('counts down from the due time while the clock runs', () => {
    const view = slaView(sla({ dueAt: '2026-12-01T13:15:00Z', usedMinutes: 100, remainingMinutes: 380 }), 'InProgress', NOW);

    expect(view.text).toBe('At risk · 1h 15m left');
    expect(view.tone).toBe('risk');
    expect(view.percent).toBe(84);
    expect(view.badge).toBe('At risk (84%)');
  });

  it('is on track under 80 percent', () => {
    const view = slaView(sla({ dueAt: '2026-12-02T11:10:00Z', targetMinutes: 1440 }), 'New', NOW);

    expect(view.text).toBe('On track · 23h 10m left');
    expect(view.tone).toBe('ok');
  });

  it('turns overdue once the due time has passed, even if the data is older', () => {
    const view = slaView(sla({ state: 'OnTrack', dueAt: '2026-12-01T09:50:00Z' }), 'InProgress', NOW);

    expect(view.text).toBe('Overdue · 2h 10m over');
    expect(view.tone).toBe('late');
    expect(view.percent).toBe(100);
  });

  it('says a long delay in days, and the target it is measured against too', () => {
    const late = slaView(sla({ state: 'Overdue', dueAt: '2026-11-26T21:40:00Z' }), 'InProgress', NOW);
    expect(late.text).toBe('Overdue · 4d 14h over');

    const met = slaView(sla({ state: 'Met', usedMinutes: 1560, targetMinutes: 4320 }), 'Resolved', NOW);
    expect(met.detail).toBe('Used 1d 2h of 3d');
  });

  it('does not move while paused', () => {
    const view = slaView(sla({ state: 'Paused', remainingMinutes: 845, targetMinutes: 1440 }), 'BlockedWaitingForApproval', NOW);

    expect(view.text).toBe('Paused · 14h 05m left');
    expect(view.tone).toBe('idle');
  });

  it('shows the outcome once resolved', () => {
    expect(slaView(sla({ state: 'Met', usedMinutes: 200 }), 'Resolved', NOW).text).toBe('Resolved within SLA');
    expect(slaView(sla({ state: 'Breached', usedMinutes: 600, remainingMinutes: -120 }), 'Resolved', NOW).tone).toBe('late');
  });
});
