import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it } from 'vitest';
import { HealthResponse, HealthService } from './health.service';

const healthy: HealthResponse = {
  status: 'Healthy',
  buildNumber: '42',
  checkedAtUtc: '2026-12-01T09:30:00Z',
  totalDurationMs: 5,
  checks: [{ name: 'database', status: 'Healthy', durationMs: 4 }],
};

describe('HealthService', () => {
  let service: HealthService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(HealthService);
    http = TestBed.inject(HttpTestingController);
  });

  it('returns the health report', () => {
    let result: HealthResponse | undefined;
    service.getHealth().subscribe((value) => (result = value));

    http.expectOne('/health').flush(healthy);

    expect(result?.status).toBe('Healthy');
  });

  it('treats a 503 with a JSON report as data, not as an error', () => {
    let result: HealthResponse | undefined;
    service.getHealth().subscribe((value) => (result = value));

    http
      .expectOne('/health')
      .flush({ ...healthy, status: 'Unhealthy' }, { status: 503, statusText: 'Service Unavailable' });

    expect(result?.status).toBe('Unhealthy');
  });
});