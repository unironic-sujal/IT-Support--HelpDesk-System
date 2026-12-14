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
import { toApiProblem } from '../../core/api/api-problem';
import { ReportGranularity, VolumeQuery, VolumeReport } from '../../core/api/reports.models';
import { ReportsService } from '../../core/api/reports.service';
import { Icon } from '../../shared/ui/icon';
import { ErrorState } from '../../shared/ui/state-panels';
import {
  absoluteDelta,
  addDays,
  formatDuration,
  inclusiveDays,
  longDate,
  relativeDelta,
  shortDate,
} from './chart-math';
import { KpiTile } from './kpi-tile';
import { TrendChart } from './trend-chart';

type Preset = 7 | 30 | 90 | 'custom';

const PRESETS: { value: 7 | 30 | 90; label: string }[] = [
  { value: 7, label: '7 days' },
  { value: 30, label: '30 days' },
  { value: 90, label: '90 days' },
];

const today = () => new Date().toISOString().slice(0, 10);

const plural = (count: number, word: string) => `${count} ${word}${count === 1 ? '' : 's'}`;

/**
 * The trends of the Operations Dashboard: how many requests were raised and resolved, how fast, how often within the deadline and how
 * the Requesters rated it, over a range the Admin chooses (7, 30 or 90 days, or two dates), each set beside the stretch of equal length
 * before it. The range governs this panel only; the live queue above it always shows now.
 */
@Component({
  selector: 'app-trends-panel',
  imports: [ErrorState, Icon, KpiTile, RouterLink, TrendChart],
  templateUrl: './trends-panel.html',
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TrendsPanel {
  private readonly reports = inject(ReportsService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly load$ = new Subject<VolumeQuery>();

  protected readonly presets = PRESETS;
  protected readonly preset = signal<Preset>(30);
  protected readonly granularity = signal<ReportGranularity>('Day');
  protected readonly custom = signal({ from: '', to: '' });
  protected readonly rangeInvalid = signal(false);

  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly report = signal<VolumeReport | null>(null);

  private readonly query = computed<VolumeQuery>(() => {
    const granularity = this.granularity();
    const preset = this.preset();
    if (preset === 'custom') {
      return { ...this.custom(), granularity };
    }

    // The 30 days are the server's own default, so the first load does not depend on the clock of this computer.
    if (preset === 30) {
      return { from: null, to: null, granularity };
    }

    const to = today();
    return { from: addDays(to, 1 - preset), to, granularity };
  });

  protected readonly isEmpty = computed(() => {
    const report = this.report();
    return report !== null && report.created === 0 && report.resolved === 0;
  });

  protected readonly emptyFrom = computed(() => {
    const report = this.report();
    return report ? longDate(report.from) : '';
  });

  protected readonly emptyTo = computed(() => {
    const report = this.report();
    return report ? longDate(report.to) : '';
  });

  protected readonly rangeText = computed(() => {
    const report = this.report();
    if (!report) {
      return '';
    }

    return `${shortDate(report.from)} – ${longDate(report.to)}, compared with ${shortDate(report.previous.from)} – ${longDate(report.previous.to)}`;
  });

  protected readonly summaryText = computed(() => {
    const report = this.report();
    if (!report) {
      return '';
    }

    const completion =
      report.completionPercent === null ? '' : ` · ${report.completionPercent}% completion rate`;
    return `${report.created} created · ${report.resolved} resolved${completion}`;
  });

  protected readonly tiles = computed(() => {
    const report = this.report();
    if (!report) {
      return null;
    }

    const before = report.previous;
    const days = inclusiveDays(report.from, report.to);
    return {
      context: `vs the previous ${days === 1 ? 'day' : `${days} days`}`,
      created: {
        value: String(report.created),
        // More requests is neither good nor bad news, so it is not coloured.
        delta: relativeDelta(report.created, before.created, 'neither'),
        series: report.points.map((point) => point.created),
      },
      resolved: {
        value: String(report.resolved),
        delta: relativeDelta(report.resolved, before.resolved, 'higher'),
        caption:
          report.completionPercent === null
            ? 'Nothing was raised in the range'
            : `${report.completionPercent}% of what was raised is resolved`,
        series: report.points.map((point) => point.resolved),
      },
      sla: {
        value: report.slaMetPercent === null ? '—' : `${report.slaMetPercent}%`,
        delta: absoluteDelta(report.slaMetPercent, before.slaMetPercent, ' pts', 0, 'higher'),
        caption:
          report.resolved === 0
            ? 'Nothing was resolved in the range'
            : `of ${plural(report.resolved, 'resolved request')} met their target`,
      },
      resolveTime: {
        value: formatDuration(report.averageResolveMinutes),
        delta: relativeDelta(report.averageResolveMinutes, before.averageResolveMinutes, 'lower'),
        caption: 'From raised to resolved, on average',
      },
      satisfaction: {
        value:
          report.satisfactionAverage === null
            ? '—'
            : `${report.satisfactionAverage.toFixed(1)} / 5`,
        delta: absoluteDelta(
          report.satisfactionAverage,
          before.satisfactionAverage,
          '',
          1,
          'higher',
        ),
        caption:
          report.satisfactionCount === 0
            ? 'No ratings in the range'
            : `${plural(report.satisfactionCount, 'rating')} from Requesters`,
      },
    };
  });

  /** Sub-categories by how much was raised. The bar is as long as that, and the filled part of it is what is resolved. */
  protected readonly subCategories = computed(() => {
    const items = [...(this.report()?.bySubCategory ?? [])].sort(
      (a, b) => b.created - a.created || a.name.localeCompare(b.name),
    );
    const peak = Math.max(1, ...items.map((item) => item.created));
    return items.map((item) => ({
      ...item,
      width: (item.created / peak) * 100,
      share: item.created === 0 ? 0 : (item.resolvedOfCreated / item.created) * 100,
      text:
        `${item.created} created · ${item.resolvedOfCreated} resolved` +
        (item.completionPercent === null ? '' : ` (${item.completionPercent}%)`) +
        (item.averageResolveMinutes === null
          ? ''
          : ` · avg ${formatDuration(item.averageResolveMinutes)}`),
    }));
  });

  constructor() {
    this.load$
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.error.set(null);
        }),
        switchMap((query) =>
          this.reports.volumes(query).pipe(
            tap((report) => this.report.set(report)),
            catchError((failure: unknown) => {
              this.error.set(toApiProblem(failure).detail ?? 'The trends could not be loaded.');
              return of(null);
            }),
            finalize(() => this.loading.set(false)),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();

    this.reload();
  }

  /** Asks again for the range on the screen. The Dashboard calls it from its Refresh button. */
  reload(): void {
    this.load$.next(this.query());
  }

  protected choose(preset: Preset): void {
    if (preset === this.preset()) {
      return;
    }

    this.rangeInvalid.set(false);
    if (preset === 'custom') {
      // Start from the range on the screen; nothing is asked for until a date changes.
      const report = this.report();
      this.custom.set({ from: report?.from ?? '', to: report?.to ?? '' });
      this.preset.set('custom');
      return;
    }

    this.preset.set(preset);
    this.reload();
  }

  protected group(value: ReportGranularity): void {
    if (this.granularity() === value) {
      return;
    }

    this.granularity.set(value);
    this.reload();
  }

  protected changeFrom(event: Event): void {
    this.setCustom((event.target as HTMLInputElement).value, this.custom().to);
  }

  protected changeTo(event: Event): void {
    this.setCustom(this.custom().from, (event.target as HTMLInputElement).value);
  }

  private setCustom(from: string, to: string): void {
    this.custom.set({ from, to });
    if (!from || !to || from > to) {
      this.rangeInvalid.set(true);
      return;
    }

    this.rangeInvalid.set(false);
    this.reload();
  }
}
