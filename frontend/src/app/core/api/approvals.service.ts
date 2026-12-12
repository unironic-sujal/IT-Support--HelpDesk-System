import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { ApprovalSummary, PendingApproval } from './requests.models';

@Injectable({ providedIn: 'root' })
export class ApprovalsService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiBaseUrl}/api/approvals`;

  /** What the menu shows: whether this person approves anything, and how many wait. Kept fresh by the shell. */
  readonly summary = signal<ApprovalSummary | null>(null);

  getPending(): Observable<PendingApproval[]> {
    return this.http.get<PendingApproval[]>(`${this.baseUrl}/pending`);
  }

  getSummary(): Observable<ApprovalSummary> {
    return this.http.get<ApprovalSummary>(`${this.baseUrl}/summary`).pipe(tap((summary) => this.summary.set(summary)));
  }

  /** Asks again, quietly. A failure leaves what the menu already shows. */
  refresh(): void {
    this.getSummary().subscribe({ error: () => undefined });
  }

  clear(): void {
    this.summary.set(null);
  }
}
