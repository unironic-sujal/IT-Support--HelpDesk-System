import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { finalize } from 'rxjs';
import { AiUsage } from '../core/api/reports.models';
import { ReportsService } from '../core/api/reports.service';
import { Icon } from '../shared/ui/icon';
import { DashboardHeader } from './dashboard-header';
import { TrendsPanel } from './dashboard/trends-panel';
import { DigestCard } from './digest-card';

const plural = (count: number, word: string) => `${count} ${word}${count === 1 ? '' : 's'}`;

/**
 * The Trends tab of the Operations Dashboard: how demand, speed and quality moved over a range of the Admin's choosing, then the
 * AI help (the written digest and how much the AI features were used). The queue as it is now is the other tab. The AI figures
 * come with the dashboard's answer; when they cannot be loaded the trends still show and the AI help is left out.
 */
@Component({
  selector: 'app-trends-page',
  imports: [DashboardHeader, DigestCard, Icon, TrendsPanel],
  template: `
    <div class="flex flex-col gap-gutter-xl animate-enter">
      <app-dashboard-header
        subheading="How demand, speed and quality have been moving, and a written reading of the numbers."
      >
        <button
          type="button"
          class="btn-secondary"
          (click)="refresh()"
          [disabled]="loading()"
          data-testid="dashboard-refresh-btn"
        >
          <app-icon name="refresh" [size]="18" />
          Refresh
        </button>
      </app-dashboard-header>

      <app-trends-panel />

      @if (usage(); as current) {
        <section class="flex flex-col gap-gutter-md" aria-label="AI help">
          @if (current.digestEnabled) {
            <app-digest-card />
          }
          <p
            class="font-mono text-mono-sm tabular-nums text-on-surface-variant"
            data-testid="dashboard-ai-usage-text"
          >
            {{ aiUsageText(current) }}
          </p>
        </section>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TrendsPage {
  private readonly reports = inject(ReportsService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly trends = viewChild(TrendsPanel);

  protected readonly loading = signal(true);
  protected readonly usage = signal<AiUsage | null>(null);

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

  protected refresh(): void {
    this.load();
    this.trends()?.reload();
  }

  private load(): void {
    this.loading.set(true);
    this.reports
      .dashboard()
      .pipe(
        finalize(() => this.loading.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (data) => this.usage.set(data.aiUsage),
        error: () => this.usage.set(null),
      });
  }
}
