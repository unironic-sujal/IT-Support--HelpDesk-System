import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map, tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { saveBlob } from '../files/save-blob';
import { AuditFilters, AuditLogEntry } from './audit.models';
import { PagedResult } from './requests.models';

/** What the export tells the screen: how many lines it holds and whether more matched than the 5,000 it can carry. */
export interface AuditExportResult {
  rows: number;
  truncated: boolean;
}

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
  exportCsv(filters: AuditFilters): Observable<AuditExportResult> {
    return this.http.get(`${this.url}/export`, { params: this.params(filters), responseType: 'blob', observe: 'response' }).pipe(
      tap((response) => saveBlob(response.body as Blob, fileNameOf(response.headers.get('content-disposition')))),
      map((response) => ({
        rows: Number(response.headers.get('x-export-rows') ?? 0),
        truncated: response.headers.get('x-export-truncated') === 'true',
      })),
    );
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

function fileNameOf(disposition: string | null): string {
  const match = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(disposition ?? '');
  return match ? decodeURIComponent(match[1]) : 'audit-log.csv';
}
