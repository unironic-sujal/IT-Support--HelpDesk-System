import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  AttachmentRules,
  DEFAULT_ATTACHMENT_RULES,
} from '../../requests/attachments/attachment-rules';
import { Attachment } from './requests.models';

@Injectable({ providedIn: 'root' })
export class AttachmentsService {
  private readonly http = inject(HttpClient);
  private readonly api = environment.apiBaseUrl;
  private rulesLoaded = false;

  /** The limits to check against. Starts with the usual ones and is replaced by what the server says. */
  readonly rules = signal<AttachmentRules>(DEFAULT_ATTACHMENT_RULES);

  /** Reads the limits once. A failure keeps the usual ones: the server still checks every file. */
  loadRules(): void {
    if (this.rulesLoaded) {
      return;
    }

    this.rulesLoaded = true;
    this.http.get<AttachmentRules>(`${this.api}/api/attachments/rules`).subscribe({
      next: (rules) => this.rules.set(rules),
      error: () => (this.rulesLoaded = false),
    });
  }

  list(requestId: number): Observable<Attachment[]> {
    return this.http.get<Attachment[]>(`${this.api}/api/requests/${requestId}/attachments`);
  }

  /** Sends the files together: the server keeps all of them or none. Answers with the request's whole list. */
  upload(requestId: number, files: File[]): Observable<Attachment[]> {
    const body = new FormData();
    for (const file of files) {
      body.append('files', file, file.name);
    }

    return this.http.post<Attachment[]>(`${this.api}/api/requests/${requestId}/attachments`, body);
  }

  /** Fetches the file with the signed-in user's token (there is no public link) and hands it to the browser as a download. */
  download(requestId: number, attachment: Attachment): Observable<Blob> {
    return this.http
      .get(`${this.api}/api/requests/${requestId}/attachments/${attachment.id}`, {
        responseType: 'blob',
      })
      .pipe(tap((blob) => saveBlob(blob, attachment.fileName)));
  }
}

function saveBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  link.rel = 'noopener';
  document.body.append(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 10_000);
}
