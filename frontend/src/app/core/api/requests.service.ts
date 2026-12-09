import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  CreateRequestPayload,
  HistoryEntry,
  PagedResult,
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

  getMine(page: number, pageSize: number): Observable<PagedResult<RequestListItem>> {
    const params = new HttpParams().set('page', page).set('pageSize', pageSize);
    return this.http.get<PagedResult<RequestListItem>>(`${this.baseUrl}/mine`, { params });
  }

  getById(id: number): Observable<RequestDetail> {
    return this.http.get<RequestDetail>(`${this.baseUrl}/${id}`);
  }

  getHistory(id: number): Observable<HistoryEntry[]> {
    return this.http.get<HistoryEntry[]>(`${this.baseUrl}/${id}/history`);
  }
}