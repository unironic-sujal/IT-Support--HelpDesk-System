import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from '../../../environments/environment';
import { CsvExportResult, saveCsv } from '../files/csv-response';
import { PagedResult } from './requests.models';
import { SignInEvent, SignInFilters } from './sign-ins.models';

@Injectable({ providedIn: 'root' })
export class SignInsService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiBaseUrl}/api/admin/sign-ins`;

  list(filters: SignInFilters): Observable<PagedResult<SignInEvent>> {
    return this.http.get<PagedResult<SignInEvent>>(this.url, {
      params: this.params(filters).set('page', filters.page).set('pageSize', filters.pageSize),
    });
  }

  /** Fetches the CSV with the signed-in user's token and saves it. The same filters as the list, without paging. */
  exportCsv(filters: SignInFilters): Observable<CsvExportResult> {
    return this.http
      .get(`${this.url}/export`, {
        params: this.params(filters),
        responseType: 'blob',
        observe: 'response',
      })
      .pipe(map((response) => saveCsv(response, 'sign-in-history.csv')));
  }

  private params(filters: SignInFilters): HttpParams {
    let params = new HttpParams();
    for (const name of ['result', 'from', 'to', 'search'] as const) {
      const value = filters[name].trim();
      if (value) {
        params = params.set(name, value);
      }
    }

    return params;
  }
}
