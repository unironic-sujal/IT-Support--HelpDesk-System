import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { AiUsage, Dashboard } from '../core/api/reports.models';
import { ReportsService } from '../core/api/reports.service';
import { Priority, RequestStatus } from '../core/api/requests.models';
import { Icon } from '../shared/ui/icon';
import { PageHeader } from '../shared/ui/page-header';
import { ErrorState } from '../shared/ui/state-panels';
import { Meter, MeterSegment } from './dashboard/meter';
import { OutageBar } from './dashboard/outage-bar';
import { TrendsPanel } from './dashboard/trends-panel';
import { DigestCard } from './digest-card';

type Params = Record<string, string | number>;

const STATUS_LABELS: Record<RequestStatus, string> = {
  New: 'New',
  InProgress: 'In Progress',
  BlockedWaitingForApproval: 'Blocked / Waiting',
  Resolved: 'Resolved',
};

const PRIORITY_ORDER: Priority[] = ['Critical', 'High', 'Medium', 'Low'];

const PRIORITY_BARS: Record<Priority, string> = {
  Critical: 'bg-error',
  High: 'bg-error/60',
  Medium: 'bg-warning',
  Low: 'bg-outline',
};

const plural = (count: number, word: string) => `${count} ${word}${count === 1 ? '' : 's'}`;

/**
 * The Operations Dashboard (US-15.1 to 15.4, US-14.6, US-8.3 AC2). The top of the page is the situation now: the open outages in one
 * bar, the four counts that need a decision, how healthy the SLA clocks are, the queue by status and priority, the Assignee workload
 * and the VPN access that ends soon. Below it the trends over a range of the Admin's choosing, then the AI help. Every count links to
 * the list it was counted from.
 */
@Component({
  selector: 'app-dashboard-page',
  imports: [
    DatePipe,
    DigestCard,
    ErrorState,
    Icon,
    Meter,
    OutageBar,
    PageHeader,
    RouterLink,
    TrendsPanel,
  ],
  templateUrl: './dashboard-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardPage {
  private readonly reports = inject(ReportsService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly trends = viewChild(TrendsPanel);

  protected readonly loading = signal(true);
  protected readonly loadError = signal<string | null>(null);
  protected readonly dashboard = signal<Dashboard | null>(null);

  private countOf(status: RequestStatus): number {
    return this.dashboard()?.byStatus.find((item) => item.status === status)?.count ?? 0;
  }

  /** How the open requests stand against their SLA clocks. Requests on hold have a stopped clock, so they are neither late nor on track. */
  protected readonly health = computed(() => {
    const data = this.dashboard();
    if (!data) {
      return null;
    }

    const { open, atRisk, overdue } = data.counts;
    const onHold = this.countOf('BlockedWaitingForApproval');
    const onTrack = Math.max(0, open - atRisk - overdue - onHold);
    const segments: MeterSegment[] = [
      { value: onTrack, tone: 'ok', label: 'On track' },
      { value: atRisk, tone: 'risk', label: 'At risk' },
      { value: overdue, tone: 'late', label: 'Overdue' },
      { value: onHold, tone: 'idle', label: 'On hold' },
    ];
    return {
      segments,
      onTrack,
      onHold,
      summary:
        open === 0
          ? 'Nothing is open right now.'
          : `${Math.round((100 * onTrack) / open)}% of the ${plural(open, 'open request')} are on track.`,
    };
  });

  /** What the four counts that need a decision are made of: the mix of the open queue, and the share each count is of it. */
  protected readonly queue = computed(() => {
    const data = this.dashboard();
    if (!data) {
      return null;
    }

    const open = data.counts.open;
    const share = (count: number) => (open === 0 ? 0 : Math.round((100 * count) / open));
    const fresh = this.countOf('New');
    const inProgress = this.countOf('InProgress');
    const onHold = this.countOf('BlockedWaitingForApproval');
    const mix: MeterSegment[] = [
      { value: fresh, tone: 'info', label: 'New' },
      { value: inProgress, tone: 'brand', label: 'In progress' },
      { value: onHold, tone: 'idle', label: 'On hold' },
    ];
    return {
      mix,
      mixText: `${fresh} new · ${inProgress} in progress · ${onHold} on hold`,
      unassigned: share(data.counts.unassigned),
      overdue: share(data.counts.overdue),
    };
  });

  protected readonly statusRows = computed(() => {
    const items = this.dashboard()?.byStatus ?? [];
    const peak = Math.max(1, ...items.map((item) => item.count));
    return items.map((item) => ({
      ...item,
      label: STATUS_LABELS[item.status],
      width: (item.count / peak) * 100,
      params: { status: item.status } as Params,
    }));
  });

  protected readonly priorityRows = computed(() => {
    const items = [...(this.dashboard()?.openByPriority ?? [])].sort(
      (a, b) => PRIORITY_ORDER.indexOf(a.priority) - PRIORITY_ORDER.indexOf(b.priority),
    );
    const peak = Math.max(1, ...items.map((item) => item.count));
    return items.map((item) => ({
      ...item,
      bar: PRIORITY_BARS[item.priority],
      width: (item.count / peak) * 100,
      params: { view: 'Open', priority: item.priority } as Params,
    }));
  });

  /** The busiest Assignee first, with a bar scaled to the busiest, the overdue part of it in red. */
  protected readonly workload = computed(() => {
    const people = [...(this.dashboard()?.workload ?? [])].sort(
      (a, b) => b.open - a.open || a.fullName.localeCompare(b.fullName),
    );
    const open = people.reduce((sum, person) => sum + person.open, 0);
    const overdue = people.reduce((sum, person) => sum + person.overdue, 0);
    const available = people.filter((person) => person.isAvailable).length;
    return {
      peak: Math.max(1, ...people.map((person) => person.open)),
      people: people.map((person) => {
        const segments: MeterSegment[] = [
          { value: person.open - person.overdue, tone: 'brand', label: 'On time' },
          { value: person.overdue, tone: 'late', label: 'Overdue' },
        ];
        return {
          ...person,
          segments,
          name: `${plural(person.open, 'open request')}, ${person.overdue} overdue`,
        };
      }),
      summary: `${open} open · ${overdue} overdue · ${available} of ${people.length} available`,
    };
  });

  /** VPN grants, soonest first, each with the part of the warning window that is left. */
  protected readonly vpn = computed(() => {
    const data = this.dashboard();
    return (data?.expiringVpn ?? []).map((grant) => {
      const segments: MeterSegment[] = [
        {
          value: grant.daysLeft,
          tone: grant.daysLeft <= 3 ? 'late' : grant.daysLeft <= 7 ? 'risk' : 'brand',
          label: 'Days left',
        },
      ];
      return { ...grant, segments, name: `Ends ${this.daysLeftText(grant.daysLeft)}` };
    });
  });

  constructor() {
    this.load();
  }

  /** "8 chat drafts, 5 raised · 1 suggestion, 1 followed", for the features that are on. */
  protected aiUsageText(usage: AiUsage): string {
    const parts: string[] = [];
    if (usage.intakeEnabled) {
      parts.push(`${plural(usage.intakeDrafts, 'chat draft')}, ${usage.intakeUsed} raised`);
    }
    if (usage.suggestionsEnabled) {
      parts.push(`${plural(usage.suggestions, 'suggestion')}, ${usage.suggestionsUsed} followed`);
    }
    if (usage.workbenchEnabled) {
      parts.push(
        `${plural(usage.prioritySuggestions, 'priority suggestion')}, ${usage.prioritySuggestionsUsed} followed`,
        `${plural(usage.catchUps, 'catch-up')}`,
        `${plural(usage.replyDrafts, 'reply draft')}, ${usage.replyDraftsUsed} posted`,
      );
    }
    if (usage.digestEnabled) {
      parts.push(plural(usage.digests, 'digest'));
    }
    return `AI help (${usage.windowDays}d): ${parts.join(' · ')}`;
  }

  protected load(): void {
    this.loading.set(true);
    this.loadError.set(null);
    this.reports
      .dashboard()
      .pipe(
        finalize(() => this.loading.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (data) => this.dashboard.set(data),
        error: (error: unknown) =>
          this.loadError.set(toApiProblem(error).detail ?? 'The dashboard could not be loaded.'),
      });
  }

  protected refresh(): void {
    this.load();
    this.trends()?.reload();
  }

  /** The list of open outages: the open requests of the first outage sub-category. */
  protected outageParams(data: Dashboard): Params {
    const first = data.openOutages[0];
    return first ? { view: 'Open', subCategoryId: first.subCategoryId } : { view: 'Open' };
  }

  protected daysLeftText(daysLeft: number): string {
    return daysLeft === 0 ? 'today' : daysLeft === 1 ? 'in 1 day' : `in ${daysLeft} days`;
  }

  protected expiryTone(daysLeft: number): string {
    return daysLeft <= 3
      ? 'bg-error-container text-on-error-container'
      : daysLeft <= 7
        ? 'bg-warning-container text-on-warning-container'
        : 'bg-info-container text-on-info-container';
  }
}
