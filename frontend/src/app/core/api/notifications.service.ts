import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AppNotification } from './notifications.models';
import { PagedResult } from './requests.models';

@Injectable({ providedIn: 'root' })
export class NotificationsService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiBaseUrl}/api/notifications`;

  list(page: number, pageSize: number, unreadOnly: boolean): Observable<PagedResult<AppNotification>> {
    const params = new HttpParams().set('page', page).set('pageSize', pageSize).set('unreadOnly', unreadOnly);
    return this.http.get<PagedResult<AppNotification>>(this.url, { params });
  }

  unreadCount(): Observable<number> {
    return this.http.get<{ count: number }>(`${this.url}/unread-count`).pipe(map((result) => result.count));
  }

  markRead(id: number): Observable<void> {
    return this.http.post<void>(`${this.url}/${id}/read`, {});
  }

  markAllRead(): Observable<number> {
    return this.http.post<{ marked: number }>(`${this.url}/read-all`, {}).pipe(map((result) => result.marked));
  }
}
