import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { finalize } from 'rxjs';
import { Digest, DigestDays } from '../core/api/ai.models';
import { AiService } from '../core/api/ai.service';
import { toApiProblem } from '../core/api/api-problem';
import { Icon } from '../shared/ui/icon';

const CHOICES: { days: DigestDays; label: string }[] = [
  { days: 7, label: 'Last 7 days' },
  { days: 30, label: 'Last 30 days' },
];

/**
 * The written digest on the Operations Dashboard. The Admin asks for it; nothing is written by itself, because the free allowance of
 * the model is small. The numbers are made by the help desk and the words only read them, so every claim can be checked under "Show
 * the numbers". The digest speaks of the team and the work, never of a person.
 */
@Component({
  selector: 'app-digest-card',
  imports: [DatePipe, Icon],
  template: `
    <article class="card flex flex-col gap-gutter-md p-gutter-lg" data-testid="digest-card">
      <header
        class="flex flex-wrap items-center justify-between gap-gutter-sm border-b border-outline-variant pb-gutter-sm"
      >
        <div class="flex flex-col gap-gutter-xs">
          <h2 class="font-title text-title-lg text-on-surface">Digest</h2>
          <span class="font-body text-body-sm text-on-surface-variant"
            >A short written reading of the numbers, made when you ask for it.</span
          >
        </div>
        <div class="flex flex-wrap items-center gap-gutter-sm">
          <div class="flex gap-gutter-xs" role="group" aria-label="Period of the digest">
            @for (choice of choices; track choice.days) {
              <button
                type="button"
                class="rounded-sm px-gutter-md py-gutter-xs font-label text-label-lg"
                [class]="
                  days() === choice.days
                    ? 'bg-surface-variant text-primary'
                    : 'text-on-surface-variant hover:bg-surface-container'
                "
                [attr.aria-pressed]="days() === choice.days"
                [disabled]="busy()"
                (click)="choose(choice.days)"
                [attr.data-testid]="'digest-days-' + choice.days + '-btn'"
              >
                {{ choice.label }}
              </button>
            }
          </div>
          <button
            type="button"
            class="btn-secondary"
            [disabled]="busy()"
            (click)="write()"
            data-testid="digest-write-btn"
          >
            <app-icon name="auto_awesome" [size]="18" />
            {{
              busy() ? 'Reading the numbers...' : digest() ? 'Write it again' : 'Write the digest'
            }}
          </button>
        </div>
      </header>

      <div aria-live="polite" class="flex flex-col gap-gutter-md">
        @if (error(); as message) {
          <div
            class="flex flex-wrap items-center justify-between gap-gutter-sm rounded-sm border border-error/30 bg-error-container px-gutter-md py-gutter-sm"
            role="alert"
            data-testid="digest-error"
          >
            <p
              class="font-body text-body-sm text-on-error-container"
              data-testid="digest-error-text"
            >
              {{ message }}
            </p>
            <button
              type="button"
              class="btn-ghost"
              (click)="write()"
              data-testid="digest-retry-btn"
            >
              <app-icon name="refresh" [size]="16" />
              Try again
            </button>
          </div>
        }

        @if (digest(); as result) {
          <div class="flex flex-col gap-gutter-md" data-testid="digest-result">
            <div class="flex items-start justify-between gap-gutter-sm">
              <p
                class="font-title text-title-md text-on-surface"
                data-testid="digest-headline-text"
              >
                {{ result.headline }}
              </p>
              <span
                class="shrink-0 rounded-sm bg-surface-container px-gutter-xs font-label text-label-md text-on-surface-variant"
                data-testid="digest-label-text"
                >{{ result.label }}</span
              >
            </div>

            @if (result.highlights.length > 0) {
              <ul class="flex flex-col gap-gutter-xs" data-testid="digest-highlights">
                @for (line of result.highlights; track $index) {
                  <li class="flex items-start gap-gutter-xs font-body text-body-md text-on-surface">
                    <app-icon
                      name="check_circle"
                      [size]="16"
                      class="mt-0.5 shrink-0 text-primary"
                    />
                    <span data-testid="digest-highlight-text">{{ line }}</span>
                  </li>
                }
              </ul>
            }

            @if (result.watch.length > 0) {
              <div class="flex flex-col gap-gutter-xs" data-testid="digest-watch">
                <span class="font-label text-label-md text-on-surface-variant">Worth a look</span>
                <ul class="flex flex-col gap-gutter-xs">
                  @for (line of result.watch; track $index) {
                    <li
                      class="flex items-start gap-gutter-xs font-body text-body-md text-on-surface"
                    >
                      <app-icon name="warning" [size]="16" class="mt-0.5 shrink-0 text-warning" />
                      <span data-testid="digest-watch-text">{{ line }}</span>
                    </li>
                  }
                </ul>
              </div>
            }

            @if (result.themes.length > 0) {
              <div class="flex flex-col gap-gutter-xs" data-testid="digest-themes">
                <span class="font-label text-label-md text-on-surface-variant"
                  >What the rating comments keep saying</span
                >
                <ul class="flex flex-wrap gap-gutter-xs">
                  @for (theme of result.themes; track $index) {
                    <li
                      class="rounded-full bg-surface-container px-gutter-md py-gutter-xs font-label text-label-md text-on-surface"
                      data-testid="digest-theme-text"
                    >
                      {{ theme }}
                    </li>
                  }
                </ul>
              </div>
            }

            <div class="flex flex-col gap-gutter-sm border-t border-outline-variant pt-gutter-sm">
              <div class="flex flex-wrap items-center justify-between gap-gutter-sm">
                <button
                  type="button"
                  class="btn-ghost"
                  [attr.aria-expanded]="showNumbers()"
                  (click)="showNumbers.set(!showNumbers())"
                  data-testid="digest-numbers-toggle-btn"
                >
                  <app-icon [name]="showNumbers() ? 'expand_less' : 'expand_more'" [size]="18" />
                  {{ showNumbers() ? 'Hide the numbers' : 'Show the numbers' }}
                </button>
                <span
                  class="font-body text-body-sm text-on-surface-variant"
                  data-testid="digest-generated-text"
                >
                  Last {{ result.days }} days, written
                  {{ result.generatedAt | date: 'dd MMM, HH:mm' }}
                </span>
              </div>
              @if (showNumbers()) {
                <dl
                  class="grid grid-cols-1 gap-x-gutter-lg gap-y-gutter-xs sm:grid-cols-2"
                  data-testid="digest-numbers"
                >
                  @for (row of result.numbers; track $index) {
                    <div
                      class="flex items-baseline justify-between gap-gutter-sm border-b border-outline-variant/50 py-gutter-xs"
                      data-testid="digest-number-row"
                    >
                      <dt
                        class="font-body text-body-sm text-on-surface-variant"
                        data-testid="digest-number-label-text"
                      >
                        {{ row.label }}
                      </dt>
                      <dd
                        class="text-right font-body text-body-sm tabular-nums text-on-surface"
                        data-testid="digest-number-value-text"
                      >
                        {{ row.value }}
                      </dd>
                    </div>
                  }
                </dl>
              }
            </div>
          </div>
        }
      </div>
    </article>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DigestCard {
  private readonly ai = inject(AiService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly choices = CHOICES;
  protected readonly days = signal<DigestDays>(7);
  protected readonly busy = signal(false);
  protected readonly digest = signal<Digest | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly showNumbers = signal(false);

  /** Another period is another digest: the one on screen is for the period it was asked for, so it goes. */
  protected choose(days: DigestDays): void {
    if (this.busy() || this.days() === days) {
      return;
    }

    this.days.set(days);
    this.digest.set(null);
    this.error.set(null);
    this.showNumbers.set(false);
  }

  protected write(): void {
    if (this.busy()) {
      return;
    }

    this.error.set(null);
    this.busy.set(true);
    this.ai
      .digest(this.days())
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: (result) => {
          this.digest.set(result);
          this.showNumbers.set(false);
        },
        error: (error: unknown) => {
          const status = toApiProblem(error).status;
          this.error.set(
            status === 429
              ? 'You asked for digests many times in a short while. Try again in a minute. The numbers on this page are always up to date.'
              : status === 404
                ? 'The digest is not available. The numbers on this page are always up to date.'
                : 'The digest could not be written right now. The numbers on this page are always up to date.',
          );
        },
      });
  }
}
