import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { PagedResult } from './requests.models';
import { AuditEntry, CreateUserPayload, UpdateUserPayload, UserFilters, UserOption, UserRecord, UserSummary } from './users.models';

@Injectable({ providedIn: 'root' })
export class UsersService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiBaseUrl}/api/admin/users`;

  list(filters: UserFilters): Observable<PagedResult<UserRecord>> {
    let params = new HttpParams().set('page', filters.page).set('pageSize', filters.pageSize);
    if (filters.role) {
      params = params.set('role', filters.role);
    }
    if (filters.status === 'active' || filters.status === 'inactive') {
      params = params.set('isActive', filters.status === 'active');
    }
    if (filters.status === 'locked') {
      params = params.set('isLocked', true);
    }
    if (filters.search.trim()) {
      params = params.set('search', filters.search.trim());
    }

    return this.http.get<PagedResult<UserRecord>>(this.url, { params });
  }

  summary(): Observable<UserSummary> {
    return this.http.get<UserSummary>(`${this.url}/summary`);
  }

  options(): Observable<UserOption[]> {
    return this.http.get<UserOption[]>(`${this.url}/options`);
  }

  create(payload: CreateUserPayload): Observable<UserRecord> {
    return this.http.post<UserRecord>(this.url, payload);
  }

  update(id: number, payload: UpdateUserPayload): Observable<UserRecord> {
    return this.http.put<UserRecord>(`${this.url}/${id}`, payload);
  }

  unlock(id: number): Observable<UserRecord> {
    return this.http.post<UserRecord>(`${this.url}/${id}/unlock`, {});
  }

  setPassword(id: number, newPassword: string): Observable<UserRecord> {
    return this.http.post<UserRecord>(`${this.url}/${id}/password`, { newPassword });
  }

  audit(id: number): Observable<AuditEntry[]> {
    return this.http.get<AuditEntry[]>(`${this.url}/${id}/audit`);
  }
}
