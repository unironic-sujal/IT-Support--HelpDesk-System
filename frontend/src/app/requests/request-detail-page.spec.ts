import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { describe, expect, it } from 'vitest';
import { HistoryEntry, RequestDetail } from '../core/api/requests.models';
import { RequestsService } from '../core/api/requests.service';
import { AuthService } from '../core/auth/auth.service';
import { RequestDetailPage } from './request-detail-page';

const detail: RequestDetail = {
  id: 12,
  reference: 'IT-000012',
  title: 'Docking station is not detected',
  description: 'The dock stopped working.\nIt worked yesterday.',
  category: 'Hardware',
  subCategory: 'Hardware',
  priority: 'Medium',
  status: 'BlockedWaitingForApproval',
  holdReason: 'Approval',
  requesterName: 'Ravi Requester',
  assigneeName: null,
  assetTag: 'LT-20489',
  deviceType: 'Laptop',
  targetSystem: null,
  slaTargetMinutes: 1440,
  createdAt: '2026-12-08T14:30:00Z',
  updatedAt: '2026-12-08T14:30:00Z',
  resolvedAt: null,
};

const history: HistoryEntry[] = [
  { id: 1, eventType: 'Created', oldValue: null, newValue: 'New', reason: null, actorName: 'Ravi Requester', createdAt: '2026-12-08T14:30:00Z' },
  { id: 2, eventType: 'StatusChanged', oldValue: 'New', newValue: 'InProgress', reason: null, actorName: 'Sam Assignee', createdAt: '2026-12-08T14:42:00Z' },
];

async function render(service: Partial<RequestsService>) {
  await TestBed.configureTestingModule({
    imports: [RequestDetailPage],
    providers: [
      provideRouter([]),
      { provide: RequestsService, useValue: service },
      { provide: AuthService, useValue: { user: () => ({ role: 'Requester' }), landingPath: () => '/my-requests' } },
      { provide: ActivatedRoute, useValue: { snapshot: { paramMap: new Map([['id', '12']]) } } },
    ],
  }).compileComponents();

  const fixture = TestBed.createComponent(RequestDetailPage);
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
  return fixture.nativeElement as HTMLElement;
}

const find = (element: HTMLElement, id: string) => element.querySelector(`[data-testid="${id}"]`);

describe('RequestDetailPage', () => {
  it('shows the request, its SLA target, the hold notice and the history newest first', async () => {
    const element = await render({ getById: () => of(detail), getHistory: () => of(history) });

    expect(find(element, 'request-detail-reference-text')?.textContent).toContain('IT-000012');
    expect(find(element, 'request-detail-title-text')?.textContent).toContain('Docking station');
    expect(find(element, 'request-detail-sla-target-text')?.textContent?.trim()).toBe('24h (Medium)');
    expect(find(element, 'request-detail-assignee-text')?.textContent?.trim()).toBe('Unassigned');
    expect(find(element, 'request-detail-hold-notice')).not.toBeNull();
    expect(find(element, 'request-detail-back-link')?.textContent).toContain('Back to My Requests');

    const items = Array.from(element.querySelectorAll('[data-testid="request-history-item"]')).map((item) => item.textContent ?? '');
    expect(items).toHaveLength(2);
    expect(items[0]).toContain('Status changed: New to In Progress');
    expect(items[1]).toContain('Request IT-000012 created');
  });

  it('says the request was not found on a 404', async () => {
    const notFound = throwError(() => new HttpErrorResponse({ status: 404, error: { status: 404, title: 'Not found' } }));
    const element = await render({ getById: () => notFound, getHistory: () => notFound });

    expect(find(element, 'request-detail-not-found-text')?.textContent).toContain('not found');
  });

  it('shows an error with a retry button when the load fails', async () => {
    const failure = throwError(() => new HttpErrorResponse({ status: 500, error: { status: 500, title: 'Boom', detail: 'Database is down' } }));
    const element = await render({ getById: () => failure, getHistory: () => failure });

    expect(find(element, 'request-detail-error-text')?.textContent).toContain('Database is down');
    expect(find(element, 'error-state-retry-btn')).not.toBeNull();
  });
});
