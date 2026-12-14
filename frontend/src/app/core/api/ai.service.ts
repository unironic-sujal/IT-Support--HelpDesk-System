import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AiFeatures, IntakeAnswer, IntakeMessage } from './ai.models';
import { ReasonCheck } from './requests.models';

/** AI help. The browser only ever talks to the HelpDesk API, never to an AI provider (US-11.1 AC1). */
@Injectable({ providedIn: 'root' })
export class AiService {
  private readonly http = inject(HttpClient);

  /** Which AI features are on, so a feature that is off is not offered. */
  features(): Observable<AiFeatures> {
    return this.http.get<AiFeatures>(`${environment.apiBaseUrl}/api/ai/features`);
  }

  /** Asks whether a VPN reason is clear. The answer is advice only (US-11.3). */
  checkReason(reason: string, subCategoryId: number): Observable<ReasonCheck> {
    return this.http.post<ReasonCheck>(`${environment.apiBaseUrl}/api/ai/check-reason`, { reason, subCategoryId });
  }

  /**
   * One turn of the intake chat. The whole chat is sent each time (the server keeps nothing) and the last message is the
   * Requester's. Nothing is saved: the answer is a draft the Requester reviews in the form.
   */
  intake(messages: IntakeMessage[], interactionId: number | null): Observable<IntakeAnswer> {
    return this.http.post<IntakeAnswer>(`${environment.apiBaseUrl}/api/ai/intake`, {
      messages,
      ...(interactionId === null ? {} : { interactionId }),
    });
  }
}
