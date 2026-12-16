import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  AdminAttentionItem,
  AiFeatures,
  AssigneeSuggestions,
  AssistantAnswer,
  AssistantMessage,
  CatchUpSummary,
  Digest,
  DigestDays,
  IntakeAnswer,
  IntakeMessage,
  PrioritySuggestion,
  ReplyDraft,
} from './ai.models';
import { ReasonCheck } from './requests.models';

/** AI help. The browser only ever talks to the HelpDesk API, never to an AI provider (US-11.1 AC1). */
@Injectable({ providedIn: 'root' })
export class AiService {
  private readonly http = inject(HttpClient);

  /** Which AI features are on, so a feature that is off is not offered. */
  features(): Observable<AiFeatures> {
    return this.http.get<AiFeatures>(`${environment.apiBaseUrl}/api/ai/features`);
  }

  /** The Assignees ranked for a request, with a pick and a reason for the first few. Admin only. Nothing is assigned. */
  assigneeSuggestions(requestId: number): Observable<AssigneeSuggestions> {
    return this.http.get<AssigneeSuggestions>(
      `${environment.apiBaseUrl}/api/requests/${requestId}/assignee-suggestions`,
    );
  }

  /** The priority the rules recommend for a request, with the reasons. Assignee or Admin only. Nothing is changed. */
  prioritySuggestion(requestId: number): Observable<PrioritySuggestion> {
    return this.http.get<PrioritySuggestion>(
      `${environment.apiBaseUrl}/api/requests/${requestId}/priority-suggestion`,
    );
  }

  /** A short summary of the conversation on a request. Assignee or Admin only. Nothing is changed. */
  catchUp(requestId: number): Observable<CatchUpSummary> {
    return this.http.get<CatchUpSummary>(
      `${environment.apiBaseUrl}/api/requests/${requestId}/catch-up`,
    );
  }

  /** A draft of a public reply, written from the public conversation only. Assignee or Admin only. Nothing is posted. */
  replyDraft(requestId: number, hint: string | null): Observable<ReplyDraft> {
    return this.http.post<ReplyDraft>(
      `${environment.apiBaseUrl}/api/requests/${requestId}/reply-draft`,
      hint === null ? {} : { hint },
    );
  }

  /** A written digest of the last 7 or 30 days. Admin only. Nothing is changed. */
  digest(days: DigestDays): Observable<Digest> {
    return this.http.get<Digest>(`${environment.apiBaseUrl}/api/admin/reports/digest`, {
      params: { days },
    });
  }

  /**
   * One question to the Assignee's assistant. The chat so far is sent every time (the server keeps nothing) and the last message is the
   * question. `utcOffsetMinutes` is the Assignee's offset from UTC, so "today" means their own day. Nothing is changed.
   */
  assistant(messages: AssistantMessage[], utcOffsetMinutes: number): Observable<AssistantAnswer> {
    return this.http.post<AssistantAnswer>(`${environment.apiBaseUrl}/api/ai/assistant`, {
      messages,
      utcOffsetMinutes,
    });
  }

  /**
   * One question to the Requester's assistant, asked the same way as the Assignee's: the chat so far, the offset from UTC, nothing changed.
   */
  requesterAssistant(
    messages: AssistantMessage[],
    utcOffsetMinutes: number,
  ): Observable<AssistantAnswer> {
    return this.http.post<AssistantAnswer>(`${environment.apiBaseUrl}/api/ai/requester-assistant`, {
      messages,
      utcOffsetMinutes,
    });
  }

  /**
   * One question to the Admin's assistant, asked the same way as the others: the chat so far, the offset from UTC, nothing changed. The
   * answer can carry the screens worth opening and what was looked at.
   */
  adminAssistant(
    messages: AssistantMessage[],
    utcOffsetMinutes: number,
  ): Observable<AssistantAnswer> {
    return this.http.post<AssistantAnswer>(`${environment.apiBaseUrl}/api/ai/admin-assistant`, {
      messages,
      utcOffsetMinutes,
    });
  }

  /** What needs the Admin's attention now, found by the help desk's rules (no model is asked). Admin only. */
  adminAttention(utcOffsetMinutes: number): Observable<AdminAttentionItem[]> {
    return this.http.get<AdminAttentionItem[]>(
      `${environment.apiBaseUrl}/api/ai/admin-assistant/attention`,
      { params: { utcOffsetMinutes } },
    );
  }

  /** Asks whether a VPN reason is clear. The answer is advice only (US-11.3). */
  checkReason(reason: string, subCategoryId: number): Observable<ReasonCheck> {
    return this.http.post<ReasonCheck>(`${environment.apiBaseUrl}/api/ai/check-reason`, {
      reason,
      subCategoryId,
    });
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
