import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from '../../../environments/environment';
import { CsvExportResult, saveCsv } from '../files/csv-response';
import { AuditFilters, AuditLogEntry } from './audit.models';
import { PagedResult } from './requests.models';

@Injectable({ providedIn: 'root' })
export class AuditService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiBaseUrl}/api/admin/audit`;

  list(filters: AuditFilters): Observable<PagedResult<AuditLogEntry>> {
    return this.http.get<PagedResult<AuditLogEntry>>(this.url, {
      params: this.params(filters).set('page', filters.page).set('pageSize', filters.pageSize),
    });
  }

  /** Fetches the CSV with the signed-in user's token and saves it. The same filters as the list, without paging. */
  exportCsv(filters: AuditFilters): Observable<CsvExportResult> {
    return this.http
      .get(`${this.url}/export`, { params: this.params(filters), responseType: 'blob', observe: 'response' })
      .pipe(map((response) => saveCsv(response, 'audit-log.csv')));
  }

  private params(filters: AuditFilters): HttpParams {
    let params = new HttpParams();
    if (filters.area) {
      params = params.set('area', filters.area);
    }
    if (filters.action) {
      params = params.set('action', filters.action);
    }
    if (filters.from) {
      params = params.set('from', filters.from);
    }
    if (filters.to) {
      params = params.set('to', filters.to);
    }
    if (filters.search.trim()) {
      params = params.set('search', filters.search.trim());
    }

    return params;
  }
}
