import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { catchError, finalize, forkJoin, of } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { AuthService } from '../core/auth/auth.service';
import { HealthResponse, HealthService, SystemInfo } from '../core/api/health.service';
import { Badge } from '../shared/ui/badge';
import { Icon } from '../shared/ui/icon';

@Component({
  selector: 'app-status-page',
  imports: [Badge, Icon],
  templateUrl: './status-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StatusPage {
  private readonly healthService = inject(HealthService);
  private readonly auth = inject(AuthService);

  protected readonly loading = signal(false);
  protected readonly health = signal<HealthResponse | null>(null);
  protected readonly info = signal<SystemInfo | null>(null);
  protected readonly errorMessage = signal<string | null>(null);

  constructor() {
    this.refresh();
  }

  /** The build and the environment are for Admins. Everyone else only learns whether the API works. */
  private maySeeDetails(): boolean {
    return this.auth.user()?.role === 'Admin' && !this.auth.mustChangePassword();
  }

  protected refresh(): void {
    this.loading.set(true);
    this.errorMessage.set(null);

    forkJoin({
      health: this.healthService.getHealth(),
      info: this.maySeeDetails() ? this.healthService.getSystemInfo().pipe(catchError(() => of(null))) : of(null),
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