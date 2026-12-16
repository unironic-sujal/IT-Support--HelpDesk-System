import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { EMPTY, Subject, catchError, finalize, map, of, switchMap, tap, timer } from 'rxjs';
import { toApiProblem } from '../../core/api/api-problem';
import {
  AUDIT_ACTIONS,
  AuditArea,
  AuditFilters,
  AuditLogEntry,
  DEFAULT_AUDIT_FILTERS,
  auditActionLabel,
  auditTarget,
  hasAuditFilters,
} from '../../core/api/audit.models';
import { AuditService } from '../../core/api/audit.service';
import { PagedResult } from '../../core/api/requests.models';
import { Notifier } from '../../core/ui/notifier';
import { badgeClasses } from '../../shared/ui/badge';
import { Icon } from '../../shared/ui/icon';
import { Pagination } from '../../shared/ui/pagination';
import { EmptyState, ErrorState, TableSkeleton } from '../../shared/ui/state-panels';
import { SystemHeader } from '../system-header';
import { auditFiltersFromParams, auditParamsFromFilters, sameAuditFilters } from './audit-query-params';

const SEARCH_DEBOUNCE_MS = 300;

/**
 * The audit log: every change an Admin made to an account or to the catalogue, newest first, with filters and a CSV export. The filters
 * are in the URL, so a link (such as the Admin assistant's "deactivated accounts") opens the log already narrowed.
 */
@Component({
  selector: 'app-audit-page',
  imports: [DatePipe, EmptyState, ErrorState, Icon, Pagination, SystemHeader, TableSkeleton],
  templateUrl: './audit-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AuditPage {
  private readonly audit = inject(AuditService);
  private readonly notifier = inject(Notifier);
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly load$ = new Subject<AuditFilters>();
  /** The text being typed, or null to drop a search that is still waiting for its pause in typing. */
  private readonly search$ = new Subject<string | null>();

  protected readonly actions = AUDIT_ACTIONS;
  protected readonly filters = signal<AuditFilters>(auditFiltersFromParams(this.route.snapshot.queryParamMap, DEFAULT_AUDIT_FILTERS));
  protected readonly loading = signal(true);
  protected readonly exporting = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly result = signal<PagedResult<AuditLogEntry> | null>(null);
  protected readonly filtered = computed(() => hasAuditFilters(this.filters()));

  constructor() {
    this.load$
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.errorMessage.set(null);
        }),
        switchMap((filters) =>
          this.audit.list(filters).pipe(
            tap((result) => this.result.set(result)),
            catchError((error: unknown) => {
              this.result.set(null);
              this.errorMessage.set(toApiProblem(error).detail ?? 'The audit log could not be loaded.');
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
        switchMap((text) => (text === null ? EMPTY : timer(SEARCH_DEBOUNCE_MS).pipe(map(() => text)))),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((search) => this.update({ search }));

    // A link to this page from the page itself (the assistant's, for one) changes the URL and not the page, so the filters follow the URL.
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const fromUrl = auditFiltersFromParams(params, this.filters());
      if (!sameAuditFilters(fromUrl, this.filters())) {
        // Text typed a moment ago must not come back over what the link chose.
        this.search$.next(null);
        this.filters.set(fromUrl);
        this.load$.next(fromUrl);
      }
    });

    this.load$.next(this.filters());
  }

  protected load(): void {
    this.load$.next(this.filters());
  }

  protected onSearch(event: Event): void {
    this.search$.next((event.target as HTMLInputElement).value);
  }

  protected setArea(event: Event): void {
    // The action list is for one area at a time, so a change of area drops an action that no longer fits.
    this.update({ area: (event.target as HTMLSelectElement).value as AuditArea, action: '' });
  }

  protected setAction(event: Event): void {
    this.update({ action: (event.target as HTMLSelectElement).value });
  }

  protected setFrom(event: Event): void {
    this.update({ from: (event.target as HTMLInputElement).value });
  }

  protected setTo(event: Event): void {
    this.update({ to: (event.target as HTMLInputElement).value });
  }

  protected clear(): void {
    // Text typed a moment ago must not come back after the filters were cleared.
    this.search$.next(null);
    this.apply({ ...DEFAULT_AUDIT_FILTERS, pageSize: this.filters().pageSize });
  }

  protected setPage(page: number): void {
    this.apply({ ...this.filters(), page });
  }

  protected setPageSize(pageSize: number): void {
    this.apply({ ...this.filters(), pageSize, page: 1 });
  }

  /** The actions that fit the chosen area (all of them when no area is chosen). */
  protected actionChoices() {
    const area = this.filters().area;
    return this.actions.filter(({ code }) => area === '' || (area === 'catalog') === /^(SubCategory|Category)/.test(code));
  }

  protected rangeInvalid(): boolean {
    const { from, to } = this.filters();
    return from !== '' && to !== '' && to < from;
  }

  protected exportCsv(): void {
    if (this.exporting()) {
      return;
    }

    this.exporting.set(true);
    this.audit
      .exportCsv(this.filters())
      .pipe(
        finalize(() => this.exporting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (done) =>
          this.notifier.success(
            done.truncated
              ? `Saved the newest ${done.rows.toLocaleString()} lines. More lines match: narrow the dates to get the rest.`
              : `Saved ${done.rows.toLocaleString()} ${done.rows === 1 ? 'line' : 'lines'}.`,
          ),
        error: (error: unknown) => this.notifier.error(toApiProblem(error).detail ?? 'The audit log could not be exported.'),
      });
  }

  protected label(entry: AuditLogEntry): string {
    return auditActionLabel(entry.action);
  }

  protected target(entry: AuditLogEntry): string | null {
    return auditTarget(entry);
  }

  protected areaBadge(entry: AuditLogEntry): string {
    return badgeClasses(entry.area === 'Users' ? 'info' : 'neutral');
  }

  private update(patch: Partial<AuditFilters>): void {
    this.apply({ ...this.filters(), page: 1, ...patch });
  }

  private apply(next: AuditFilters): void {
    this.filters.set(next);
    void this.router.navigate([], { relativeTo: this.route, queryParams: auditParamsFromFilters(next), replaceUrl: true });
    this.load$.next(next);
  }
}
