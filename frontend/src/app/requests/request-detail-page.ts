import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { finalize, forkJoin } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { HistoryEntry, RequestDetail } from '../core/api/requests.models';
import { RequestsService } from '../core/api/requests.service';
import { AuthService } from '../core/auth/auth.service';
import { PriorityBadge } from '../shared/badges/priority-badge';
import { StatusBadge } from '../shared/badges/status-badge';

@Component({
  selector: 'app-request-detail-page',
  imports: [DatePipe, MatButtonModule, MatCardModule, MatProgressSpinnerModule, PriorityBadge, RouterLink, StatusBadge],
  templateUrl: './request-detail-page.html',
  styleUrl: './request-detail-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RequestDetailPage {
  private readonly route = inject(ActivatedRoute);
  private readonly requestsService = inject(RequestsService);
  private readonly auth = inject(AuthService);

  protected readonly loading = signal(true);
  protected readonly notFound = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly detail = signal<RequestDetail | null>(null);
  protected readonly history = signal<HistoryEntry[]>([]);
  protected readonly backPath = computed(() => {
    const user = this.auth.user();
    return user ? this.auth.landingPath(user.role) : '/login';
  });

  constructor() {
    const id = Number(this.route.snapshot.paramMap.get('id'));

    forkJoin({ detail: this.requestsService.getById(id), history: this.requestsService.getHistory(id) })
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: ({ detail, history }) => {
          this.detail.set(detail);
          this.history.set(history);
        },
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          if (problem.status === 404) {
            this.notFound.set(true);
          } else {
            this.errorMessage.set(problem.detail ?? 'The request could not be loaded.');
          }
        },
      });
  }

  protected describeEvent(entry: HistoryEntry): string {
    switch (entry.eventType) {
      case 'Created':
        return `Request created. Status: ${entry.newValue ?? 'New'}.`;
      default:
        return entry.reason ?? entry.eventType;
    }
  }
}