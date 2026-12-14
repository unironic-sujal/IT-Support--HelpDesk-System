import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { Subject, catchError, finalize, of, switchMap, tap } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import {
  AiUsage,
  Dashboard,
  Outage,
  ReportGranularity,
  VolumeQuery,
  VolumeReport,
} from '../core/api/reports.models';
import { ReportsService } from '../core/api/reports.service';
import { Priority, RequestStatus } from '../core/api/requests.models';
import { formatMinutes } from '../core/format/duration';
import { DigestCard } from './digest-card';
import { Icon } from '../shared/ui/icon';
import { PageHeader } from '../shared/ui/page-header';
import { ErrorState } from '../shared/ui/state-panels';

type Params = Record<string, string | number>;

const STATUS_LABELS: Record<RequestStatus, string> = {
  New: 'New',
  InProgress: 'In Progress',
  BlockedWaitingForApproval: 'Blocked / Waiting',
  Resolved: 'Resolved',
};

const PRESETS = [
  { days: 7, label: 'Last 7 days' },
  { days: 30, label: 'Last 30 days' },
  { days: 90, label: 'Last 90 days' },
];

const PRIORITY_ORDER: Priority[] = ['Critical', 'High', 'Medium', 'Low'];

const PRIORITY_BARS: Record<Priority, string> = {
  Critical: 'bg-error',
  High: 'bg-error',
  Medium: 'bg-warning',
  Low: 'bg-outline',
};

const DAY_MS = 86_400_000;

function toDateInput(date: Date): string {
  const month = String(date.getMonth() + 1).padStart(2, '0');
  const day = String(date.getDate()).padStart(2, '0');
  return `${date.getFullYear()}-${month}-${day}`;
}

/**
 * The Operations Dashboard (US-15.1 to 15.4, US-14.6, US-8.3 AC2): queue health, open outages, Assignee workload,
 * VPN access that ends soon and a request volume report. Every count links to the list it was counted from.
 */
@Component({
  selector: 'app-dashboard-page',
  imports: [DatePipe, DigestCard, ErrorState, Icon, PageHeader, RouterLink],
  templateUrl: './dashboard-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardPage {
  private readonly reports = inject(ReportsService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly loadVolume$ = new Subject<VolumeQuery>();

  protected readonly presets = PRESETS;
  protected readonly loading = signal(true);
  protected readonly loadError = signal<string | null>(null);
  protected readonly dashboard = signal<Dashboard | null>(null);

  protected readonly volumeQuery = signal<VolumeQuery>({
    from: null,
    to: null,
    granularity: 'Day',
  });
  protected readonly volumeLoading = signal(true);
  protected readonly volumeError = signal<string | null>(null);
  protected readonly volume = signal<VolumeReport | null>(null);
  protected readonly rangeInvalid = signal(false);

  /** The range as the person sees it: the server's answer once it is known, so the default shows real dates. */
  protected readonly range = computed(() => ({
    from: this.volumeQuery().from ?? this.volume()?.from ?? '',
    to: this.volumeQuery().to ?? this.volume()?.to ?? '',
  }));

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

  /** Bars for the volume chart, scaled to the busiest period. */
  protected readonly bars = computed(() => {
    const points = this.volume()?.points ?? [];
    const peak = Math.max(1, ...points.flatMap((point) => [point.created, point.resolved]));
    return points.map((point) => ({
      ...point,
      createdHeight: (point.created / peak) * 100,
      resolvedHeight: (point.resolved / peak) * 100,
    }));
  });

  protected readonly maxOpen = computed(() =>
    Math.max(1, ...(this.dashboard()?.workload ?? []).map((item) => item.open)),
  );

  constructor() {
    this.loadVolume$
      .pipe(
        tap(() => {
          this.volumeLoading.set(true);
          this.volumeError.set(null);
        }),
        switchMap((query) =>
          this.reports.volumes(query).pipe(
            tap((report) => this.volume.set(report)),
            catchError((error: unknown) => {
              this.volumeError.set(
                toApiProblem(error).detail ?? 'The volume report could not be loaded.',
              );
              return of(null);
            }),
            finalize(() => this.volumeLoading.set(false)),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();

    this.load();
    this.loadVolume$.next(this.volumeQuery());
  }

  /** "8 chat drafts, 5 raised · 1 suggestion, 1 followed", for the features that are on. */
  protected aiUsageText(usage: AiUsage): string {
    const plural = (count: number, word: string) => `${count} ${word}${count === 1 ? '' : 's'}`;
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
    this.loadVolume$.next(this.volumeQuery());
  }

  protected reloadVolume(): void {
    this.loadVolume$.next(this.volumeQuery());
  }

  protected preset(days: number): void {
    const to = new Date();
    const from = new Date(to.getTime() - (days - 1) * DAY_MS);
    this.setRange(toDateInput(from), toDateInput(to));
  }

  protected isPreset(days: number): boolean {
    const { from, to } = this.range();
    if (!from || !to) {
      return false;
    }

    const span = Math.round((new Date(to).getTime() - new Date(from).getTime()) / DAY_MS) + 1;
    return span === days && to === toDateInput(new Date());
  }

  protected changeFrom(event: Event): void {
    this.setRange((event.target as HTMLInputElement).value, this.range().to);
  }

  protected changeTo(event: Event): void {
    this.setRange(this.range().from, (event.target as HTMLInputElement).value);
  }

  protected granularity(value: ReportGranularity): void {
    if (this.volumeQuery().granularity === value) {
      return;
    }

    this.volumeQuery.update((query) => ({ ...query, granularity: value }));
    this.loadVolume$.next(this.volumeQuery());
  }

  private setRange(from: string, to: string): void {
    if (!from || !to || from > to) {
      this.rangeInvalid.set(true);
      return;
    }

    this.rangeInvalid.set(false);
    this.volumeQuery.update((query) => ({ ...query, from, to }));
    this.loadVolume$.next(this.volumeQuery());
  }

  protected hours(minutes: number | null): string {
    return minutes === null ? 'n/a' : formatMinutes(minutes);
  }

  protected outageSla(outage: Outage): string {
    if (outage.slaState === 'Paused') {
      return 'SLA paused';
    }

    return outage.remainingMinutes >= 0
      ? `SLA: ${formatMinutes(outage.remainingMinutes)} remaining`
      : `SLA: ${formatMinutes(-outage.remainingMinutes)} overdue`;
  }

  /** The list of open outages: the open requests of the first outage sub-category. */
  protected outageParams(data: Dashboard): Params {
    const first = data.openOutages[0];
    return first ? { view: 'Open', subCategoryId: first.subCategoryId } : { view: 'Open' };
  }

  protected workloadWidth(open: number): number {
    return (open / this.maxOpen()) * 100;
  }

  protected expiryTone(daysLeft: number): string {
    return daysLeft <= 3
      ? 'bg-error-container text-on-error-container'
      : 'bg-warning-container text-on-warning-container';
  }

  protected daysLeftText(daysLeft: number): string {
    return daysLeft === 0 ? 'today' : daysLeft === 1 ? 'in 1 day' : `in ${daysLeft} days`;
  }
}
