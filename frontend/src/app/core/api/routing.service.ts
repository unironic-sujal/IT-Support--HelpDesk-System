import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { Routing, RoutingChange } from './routing.models';

@Injectable({ providedIn: 'root' })
export class RoutingService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiBaseUrl}/api/admin/routing`;

  get(): Observable<Routing> {
    return this.http.get<Routing>(this.url);
  }

  save(assignees: RoutingChange[]): Observable<Routing> {
    return this.http.put<Routing>(this.url, { assignees });
  }
}
