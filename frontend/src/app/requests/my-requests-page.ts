import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatTableModule } from '@angular/material/table';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { PagedResult, RequestListItem } from '../core/api/requests.models';
import { RequestsService } from '../core/api/requests.service';
import { PriorityBadge } from '../shared/badges/priority-badge';
import { StatusBadge } from '../shared/badges/status-badge';

@Component({
  selector: 'app-my-requests-page',
  imports: [
    DatePipe,
    MatButtonModule,
    MatCardModule,
    MatPaginatorModule,
    MatProgressSpinnerModule,
    MatTableModule,
    PriorityBadge,
    RouterLink,
    StatusBadge,
  ],
  templateUrl: './my-requests-page.html',
  styleUrl: './my-requests-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MyRequestsPage {
  private readonly requestsService = inject(RequestsService);
  private page = 1;
  private pageSize = 10;

  protected readonly columns = ['reference', 'title', 'subCategory', 'priority', 'status', 'assignee', 'createdAt'];
  protected readonly pageSizeOptions = [10, 25, 50];
  protected readonly loading = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly result = signal<PagedResult<RequestListItem> | null>(null);

  constructor() {
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.errorMessage.set(null);

    this.requestsService
      .getMine(this.page, this.pageSize)
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: (result) => this.result.set(result),
        error: (error: unknown) => {
          this.result.set(null);
          this.errorMessage.set(toApiProblem(error).detail ?? 'Your requests could not be loaded.');
        },
      });
  }

  protected onPage(event: PageEvent): void {
    this.page = event.pageIndex + 1;
    this.pageSize = event.pageSize;
    this.load();
  }
}