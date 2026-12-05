import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { catchError, finalize, forkJoin, of } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { HealthResponse, HealthService, SystemInfo } from '../core/api/health.service';

@Component({
  selector: 'app-status-page',
  imports: [MatButtonModule, MatCardModule, MatProgressSpinnerModule],
  templateUrl: './status-page.html',
  styleUrl: './status-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StatusPage {
  private readonly healthService = inject(HealthService);

  protected readonly loading = signal(false);
  protected readonly health = signal<HealthResponse | null>(null);
  protected readonly info = signal<SystemInfo | null>(null);
  protected readonly errorMessage = signal<string | null>(null);

  constructor() {
    this.refresh();
  }

  protected refresh(): void {
    this.loading.set(true);
    this.errorMessage.set(null);

    forkJoin({
      health: this.healthService.getHealth(),
      info: this.healthService.getSystemInfo().pipe(catchError(() => of(null))),
    })
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: ({ health, info }) => {
          this.health.set(health);
          this.info.set(info);
        },
        error: (error: unknown) => {
          this.health.set(null);
          this.info.set(null);
          this.errorMessage.set(toApiProblem(error).detail ?? 'The API could not be reached.');
        },
      });
  }
}