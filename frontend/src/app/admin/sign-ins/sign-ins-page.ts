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
import { ActivatedRoute, Router } from '@angular/router';
import { EMPTY, Subject, catchError, finalize, map, of, switchMap, tap, timer } from 'rxjs';
import { toApiProblem } from '../../core/api/api-problem';
import { PagedResult } from '../../core/api/requests.models';
import {
  DEFAULT_SIGN_IN_FILTERS,
  SIGN_IN_OUTCOME_LABELS,
  SIGN_IN_RESULTS,
  SignInEvent,
  SignInFilters,
  hasSignInFilters,
} from '../../core/api/sign-ins.models';
import { SignInsService } from '../../core/api/sign-ins.service';
import { csvSavedMessage } from '../../core/files/csv-response';
import { Notifier } from '../../core/ui/notifier';
import { BadgeTone, badgeClasses } from '../../shared/ui/badge';
import { Icon } from '../../shared/ui/icon';
import { Pagination } from '../../shared/ui/pagination';
import { EmptyState, ErrorState, TableSkeleton } from '../../shared/ui/state-panels';
import { SystemHeader } from '../system-header';
import {
  sameSignInFilters,
  signInFiltersFromParams,
  signInParamsFromFilters,
} from './sign-ins-query-params';

const SEARCH_DEBOUNCE_MS = 300;

/**
 * The sign-in history: every attempt to sign in, newest first, with filters and a CSV export. The filters are in the URL, so a link opens
 * the history already narrowed.
 */
@Component({
  selector: 'app-sign-ins-page',
  imports: [DatePipe, EmptyState, ErrorState, Icon, Pagination, SystemHeader, TableSkeleton],
  templateUrl: './sign-ins-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SignInsPage {
  private readonly signIns = inject(SignInsService);
  private readonly notifier = inject(Notifier);
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly load$ = new Subject<SignInFilters>();
  /** The text being typed, or null to drop a search that is still waiting for its pause in typing. */
  private readonly search$ = new Subject<string | null>();

  protected readonly results = SIGN_IN_RESULTS;
  protected readonly filters = signal<SignInFilters>(
    signInFiltersFromParams(this.route.snapshot.queryParamMap),
  );
  protected readonly loading = signal(true);
  protected readonly exporting = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly result = signal<PagedResult<SignInEvent> | null>(null);
  protected readonly filtered = computed(() => hasSignInFilters(this.filters()));
  protected readonly rangeInvalid = computed(() => {
    const { from, to } = this.filters();
    return from !== '' && to !== '' && to < from;
  });

  constructor() {
    this.load$
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.errorMessage.set(null);
        }),
        switchMap((filters) =>
          this.signIns.list(filters).pipe(
            tap((result) => this.result.set(result)),
            catchError((error: unknown) => {
              this.result.set(null);
              this.errorMessage.set(
                toApiProblem(error).detail ?? 'The sign-in history could not be loaded.',
              );
              return of(null);
            }),
            finalize(() => this.loading.set(false)),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();

    this.search$
      .pipe(
        switchMap((text) =>
          text === null ? EMPTY : timer(SEARCH_DEBOUNCE_MS).pipe(map(() => text)),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((search) => this.update({ search }));

    // A link to this page from the page itself (the assistant's, for one) changes the URL and not the page, so the filters follow the URL.
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const fromUrl = signInFiltersFromParams(params, this.filters());
      if (!sameSignInFilters(fromUrl, this.filters())) {
        // Text typed a moment ago must not come back over what the link chose.
        this.search$.next(null);
        this.filters.set(fromUrl);
        this.load$.next(fromUrl);
      }
    });

    this.load();
  }

  protected load(): void {
    this.load$.next(this.filters());
  }

  protected onSearch(event: Event): void {
    this.search$.next((event.target as HTMLInputElement).value);
  }

  protected setFilter(name: 'result' | 'from' | 'to', event: Event): void {
    this.update({ [name]: (event.target as HTMLInputElement | HTMLSelectElement).value });
  }

  protected clear(): void {
    // Text typed a moment ago must not come back after the filters were cleared.
    this.search$.next(null);
    this.apply({ ...DEFAULT_SIGN_IN_FILTERS, pageSize: this.filters().pageSize });
  }

  protected setPage(page: number): void {
    this.apply({ ...this.filters(), page });
  }

  protected setPageSize(pageSize: number): void {
    this.update({ pageSize });
  }

  protected exportCsv(): void {
    if (this.exporting()) {
      return;
    }

    this.exporting.set(true);
    this.signIns
      .exportCsv(this.filters())
      .pipe(
        finalize(() => this.exporting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (done) => this.notifier.success(csvSavedMessage(done)),
        error: (error: unknown) =>
          this.notifier.error(
            toApiProblem(error).detail ?? 'The sign-in history could not be exported.',
          ),
      });
  }

  protected label(event: SignInEvent): string {
    return SIGN_IN_OUTCOME_LABELS[event.outcome] ?? event.outcome;
  }

  /** Locking is what an Admin has to notice, so only that is red. */
  protected badge(event: SignInEvent): string {
    const locked = event.outcome === 'AccountLocked' || event.outcome === 'RefusedWhileLocked';
    const tone: BadgeTone = event.outcome === 'SignedIn' ? 'success' : locked ? 'error' : 'warning';
    return badgeClasses(tone);
  }

  private update(patch: Partial<SignInFilters>): void {
    this.apply({ ...this.filters(), page: 1, ...patch });
  }

  private apply(next: SignInFilters): void {
    this.filters.set(next);
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: signInParamsFromFilters(next),
      replaceUrl: true,
    });
    this.load$.next(next);
  }
}
