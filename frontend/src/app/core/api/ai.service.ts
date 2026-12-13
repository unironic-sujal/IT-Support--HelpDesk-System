import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { ReasonCheck } from './requests.models';

/** AI help. The browser only ever talks to the HelpDesk API, never to an AI provider (US-11.1 AC1). */
@Injectable({ providedIn: 'root' })
export class AiService {
  private readonly http = inject(HttpClient);

  /** Asks whether a VPN reason is clear. The answer is advice only (US-11.3). */
  checkReason(reason: string, subCategoryId: number): Observable<ReasonCheck> {
    return this.http.post<ReasonCheck>(`${environment.apiBaseUrl}/api/ai/check-reason`, { reason, subCategoryId });
  }
}
