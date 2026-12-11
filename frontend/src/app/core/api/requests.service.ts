import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  CreateRequestPayload,
  HistoryEntry,
  MyRequestsSummary,
  PagedResult,
  RequestListFilters,
  RequestDetail,
  RequestListItem,
} from './requests.models';

@Injectable({ providedIn: 'root' })
export class RequestsService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiBaseUrl}/api/requests`;

  create(payload: CreateRequestPayload): Observable<RequestDetail> {
    return this.http.post<RequestDetail>(this.baseUrl, payload);
  }

  getMine(filters: RequestListFilters): Observable<PagedResult<RequestListItem>> {
    return this.http.get<PagedResult<RequestListItem>>(`${this.baseUrl}/mine`, { params: toParams(filters) });
  }

  getMineSummary(): Observable<MyRequestsSummary> {
    return this.http.get<MyRequestsSummary>(`${this.baseUrl}/mine/summary`);
  }

  getById(id: number): Observable<RequestDetail> {
    return this.http.get<RequestDetail>(`${this.baseUrl}/${id}`);
  }

  getHistory(id: number): Observable<HistoryEntry[]> {
    return this.http.get<HistoryEntry[]>(`${this.baseUrl}/${id}/history`);
  }
}

/** Only the filters that are set go into the query string. */
export function toParams(filters: RequestListFilters): HttpParams {
  let params = new HttpParams()
    .set('page', filters.page)
    .set('pageSize', filters.pageSize)
    .set('sort', filters.sort)
    .set('descending', filters.descending);

  if (filters.status) {
    params = params.set('status', filters.status);
  }
  if (filters.priority) {
    params = params.set('priority', filters.priority);
  }
  if (filters.subCategoryId) {
    params = params.set('subCategoryId', filters.subCategoryId);
  }
  if (filters.search.trim()) {
    params = params.set('search', filters.search.trim());
  }
  if (filters.createdFrom) {
    params = params.set('createdFrom', filters.createdFrom);
  }
  if (filters.createdTo) {
    params = params.set('createdTo', filters.createdTo);
  }

  return params;
}
