import { HttpResponse } from '@angular/common/http';
import { saveBlob } from './save-blob';

/** What an export tells the screen: how many lines it holds and whether more matched than the 5,000 it can carry. */
export interface CsvExportResult {
  rows: number;
  truncated: boolean;
}

/** Saves the CSV file of an answer under the name the server gave it. */
export function saveCsv(response: HttpResponse<Blob>, fallbackName: string): CsvExportResult {
  const match = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(
    response.headers.get('content-disposition') ?? '',
  );
  saveBlob(response.body as Blob, match ? decodeURIComponent(match[1]) : fallbackName);
  return {
    rows: Number(response.headers.get('x-export-rows') ?? 0),
    truncated: response.headers.get('x-export-truncated') === 'true',
  };
}

/** What the screen says after an export. */
export function csvSavedMessage({ rows, truncated }: CsvExportResult): string {
  return truncated
    ? `Saved the newest ${rows.toLocaleString()} lines. More lines match: narrow the dates to get the rest.`
    : `Saved ${rows.toLocaleString()} ${rows === 1 ? 'line' : 'lines'}.`;
}
