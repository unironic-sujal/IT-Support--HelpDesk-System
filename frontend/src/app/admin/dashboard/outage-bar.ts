import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Outage } from '../../core/api/reports.models';
import { Priority, SlaState } from '../../core/api/requests.models';
import { formatMinutes } from '../../core/format/duration';
import { Badge, BadgeTone } from '../../shared/ui/badge';
import { Icon } from '../../shared/ui/icon';
import { PriorityBadge } from '../../shared/badges/priority-badge';

const SLA_RANK: Record<SlaState, number> = {
  Overdue: 0,
  AtRisk: 1,
  OnTrack: 2,
  Paused: 3,
  Breached: 0,
  Met: 3,
};
const PRIORITY_RANK: Record<Priority, number> = { Critical: 0, High: 1, Medium: 2, Low: 3 };

interface OutageRow {
  outage: Outage;
  /** "30m overdue", "1h 15m left" or "paused": what the deadline looks like, in words, to follow "SLA". */
  sla: string;
  tone: BadgeTone;
  assignee: string;
}

function slaOf(outage: Outage): { text: string; tone: BadgeTone } {
  switch (outage.slaState) {
    case 'Paused':
      return { text: 'paused', tone: 'neutral' };
    case 'Overdue':
    case 'Breached':
      return { text: `${formatMinutes(-outage.remainingMinutes)} overdue`, tone: 'critical' };
    case 'AtRisk':
      return { text: `${formatMinutes(outage.remainingMinutes)} left`, tone: 'warning' };
    default:
      return { text: `${formatMinutes(outage.remainingMinutes)} left`, tone: 'success' };
  }
}

/**
 * The open outages (US-14.6) as one bar instead of a tile each: how many there are, how many are late, and the most urgent one in
 * full. With more than one, a button opens the whole list, most urgent first. With none, a quiet line says so.
 */
@Component({
  selector: 'app-outage-bar',
  imports: [Badge, Icon, PriorityBadge, RouterLink],
  templateUrl: './outage-bar.html',
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OutageBar {
  readonly outages = input.required<Outage[]>();
  /** Outages that were open once and are resolved now. */
  readonly resolved = input(0);
  /** The query of the request list that shows the open outages. */
  readonly listParams = input<Record<string, string | number>>({ view: 'Open' });

  protected readonly expanded = signal(false);

  /** Most urgent first: past the deadline, then close to it, then the rest; within a state the higher priority and the sooner deadline. */
  protected readonly rows = computed<OutageRow[]>(() =>
    [...this.outages()]
      .sort(
        (a, b) =>
          SLA_RANK[a.slaState] - SLA_RANK[b.slaState] ||
          PRIORITY_RANK[a.priority] - PRIORITY_RANK[b.priority] ||
          a.remainingMinutes - b.remainingMinutes,
      )
      .map((outage) => {
        const sla = slaOf(outage);
        return {
          outage,
          sla: sla.text,
          tone: sla.tone,
          assignee: outage.assigneeName ? `Assigned to ${outage.assigneeName}` : 'Not assigned yet',
        };
      }),
  );

  protected readonly lead = computed(() => this.rows()[0] ?? null);
  protected readonly late = computed(
    () =>
      this.outages().filter((item) => item.slaState === 'Overdue' || item.slaState === 'Breached')
        .length,
  );
  protected readonly atRisk = computed(
    () => this.outages().filter((item) => item.slaState === 'AtRisk').length,
  );
  protected readonly unassigned = computed(
    () => this.outages().filter((item) => !item.assigneeName).length,
  );

  protected readonly heading = computed(() => {
    const count = this.outages().length;
    return `${count} open ${count === 1 ? 'outage' : 'outages'}`;
  });

  protected toggle(): void {
    this.expanded.update((value) => !value);
  }
}
