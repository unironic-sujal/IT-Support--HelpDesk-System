import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, of, throwError } from 'rxjs';
import { environment } from '../../../environments/environment';

export interface HealthCheckEntry {
  name: string;
  status: string;
  durationMs: number;
}

export interface HealthResponse {
  status: string;
  buildNumber: string;
  checkedAtUtc: string;
  totalDurationMs: number;
  checks: HealthCheckEntry[];
}

export interface SystemInfo {
  name: string;
  buildNumber: string;
  environment: string;
  utcNow: string;
  subCategoryCount: number;
}

@Injectable({ providedIn: 'root' })
export class HealthService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiBaseUrl;

  /** A 503 from /health still carries the JSON report, so it is returned as data. */
  getHealth(): Observable<HealthResponse> {
    return this.http.get<HealthResponse>(`${this.baseUrl}/health`).pipe(
      catchError((error: HttpErrorResponse) =>
        error.status === 503 && error.error?.status ? of(error.error as HealthResponse) : throwError(() => error),
      ),
    );
  }

  getSystemInfo(): Observable<SystemInfo> {
    return this.http.get<SystemInfo>(`${this.baseUrl}/api/system/info`);
  }
}