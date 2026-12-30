import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  AllRequestItem,
  AllRequestsFilters,
  AllRequestsSummary,
  AssignedRequestItem,
  AssignedRequestsFilters,
  AssignedSummary,
  ChangePriorityPayload,
  ChangeStatusPayload,
  CreateRequestPayload,
  HistoryEntry,
  MyRequestsFilters,
  MyRequestsSummary,
  PagedResult,
  RequestComment,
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

  getMine(filters: MyRequestsFilters): Observable<PagedResult<RequestListItem>> {
    let params = toParams(filters);
    if (filters.open) {
      params = params.set('open', true);
    }
    if (filters.needsReply) {
      params = params.set('needsReply', true);
    }

    return this.http.get<PagedResult<RequestListItem>>(`${this.baseUrl}/mine`, { params });
  }

  getMineSummary(): Observable<MyRequestsSummary> {
    return this.http.get<MyRequestsSummary>(`${this.baseUrl}/mine/summary`);
  }

  getAssigned(filters: AssignedRequestsFilters): Observable<PagedResult<AssignedRequestItem>> {
    let params = toParams(filters);
    if (filters.view !== 'Open') {
      params = params.set('view', filters.view);
    }

    return this.http.get<PagedResult<AssignedRequestItem>>(`${this.baseUrl}/assigned`, { params });
  }

  getAssignedSummary(): Observable<AssignedSummary> {
    return this.http.get<AssignedSummary>(`${this.baseUrl}/assigned/summary`);
  }

  getAll(filters: AllRequestsFilters): Observable<PagedResult<AllRequestItem>> {
    let params = toParams(filters);
    if (filters.view !== 'All') {
      params = params.set('view', filters.view);
    }
    if (filters.assigneeId) {
      params = params.set('assigneeId', filters.assigneeId);
    }

    return this.http.get<PagedResult<AllRequestItem>>(`${this.baseUrl}/all`, { params });
  }

  getAllSummary(): Observable<AllRequestsSummary> {
    return this.http.get<AllRequestsSummary>(`${this.baseUrl}/all/summary`);
  }

  changeStatus(id: number, payload: ChangeStatusPayload): Observable<RequestDetail> {
    return this.http.post<RequestDetail>(`${this.baseUrl}/${id}/status`, payload);
  }

  reopen(id: number, reason: string, rowVersion: string): Observable<RequestDetail> {
    return this.http.post<RequestDetail>(`${this.baseUrl}/${id}/reopen`, { reason, rowVersion });
  }

  rate(id: number, score: number, comment: string | null): Observable<RequestDetail> {
    return this.http.put<RequestDetail>(`${this.baseUrl}/${id}/rating`, { score, comment });
  }

  approve(id: number, reason: string | null, rowVersion: string | null): Observable<RequestDetail> {
    return this.http.post<RequestDetail>(`${this.baseUrl}/${id}/approve`, { reason, rowVersion });
  }

  reject(id: number, reason: string, rowVersion: string | null): Observable<RequestDetail> {
    return this.http.post<RequestDetail>(`${this.baseUrl}/${id}/reject`, { reason, rowVersion });
  }

  changePriority(id: number, payload: ChangePriorityPayload): Observable<RequestDetail> {
    return this.http.post<RequestDetail>(`${this.baseUrl}/${id}/priority`, payload);
  }

  /** suggestionInteractionId is sent only when the Assignee is the one a suggestion picked, so its use is counted. */
  assign(
    id: number,
    assigneeId: number,
    rowVersion: string,
    suggestionInteractionId: number | null = null,
  ): Observable<RequestDetail> {
    return this.http.post<RequestDetail>(`${this.baseUrl}/${id}/assign`, {
      assigneeId,
      rowVersion,
      ...(suggestionInteractionId === null ? {} : { suggestionInteractionId }),
    });
  }

  /** The Assignee asks the Admins to give the request to someone else. */
  askReassign(id: number, reason: string, rowVersion: string): Observable<RequestDetail> {
    return this.http.post<RequestDetail>(`${this.baseUrl}/${id}/reassign-ask`, { reason, rowVersion });
  }

  withdrawReassignAsk(id: number, rowVersion: string): Observable<RequestDetail> {
    return this.http.post<RequestDetail>(`${this.baseUrl}/${id}/reassign-ask/withdraw`, { rowVersion });
  }

  /** An Admin leaves the request with its Assignee and says why. */
  declineReassignAsk(id: number, reason: string, rowVersion: string): Observable<RequestDetail> {
    return this.http.post<RequestDetail>(`${this.baseUrl}/${id}/reassign-ask/decline`, { reason, rowVersion });
  }

  getComments(id: number): Observable<RequestComment[]> {
    return this.http.get<RequestComment[]>(`${this.baseUrl}/${id}/comments`);
  }

  /** A reply that started as an AI draft sends the draft's id, so the draft counts as used. */
  addComment(
    id: number,
    body: string,
    isInternal: boolean,
    draftInteractionId: number | null = null,
  ): Observable<RequestComment> {
    return this.http.post<RequestComment>(`${this.baseUrl}/${id}/comments`, {
      body,
      isInternal,
      ...(draftInteractionId === null ? {} : { draftInteractionId }),
    });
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
