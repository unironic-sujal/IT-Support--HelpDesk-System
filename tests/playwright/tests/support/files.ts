import { APIRequestContext, expect } from '@playwright/test';
import { apiUrl } from './env';

/** The first bytes of a real PNG, then a few more: the server checks the type from the contents. */
export const PNG = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0, 0, 0, 13, 73, 72, 68, 82]);
/** A Windows program, which starts with "MZ". Renamed to .png it must be refused. */
export const EXE = Buffer.from([0x4d, 0x5a, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00]);
export const LOG = Buffer.from('2026-12-01 09:00:01 ERROR dock firmware 1.2.3 failed to load\n');

export interface Upload {
  name: string;
  buffer: Buffer;
  mimeType?: string;
}

/** Sends the files in one multipart request, the way the web app does. */
export function uploadFiles(request: APIRequestContext, headers: Record<string, string>, requestId: number, files: Upload[]) {
  const form = new FormData();
  for (const file of files) {
    form.append('files', new Blob([new Uint8Array(file.buffer)], { type: file.mimeType ?? 'application/octet-stream' }), file.name);
  }

  return request.post(`${apiUrl}/api/requests/${requestId}/attachments`, { headers, multipart: form });
}

export async function listFiles(request: APIRequestContext, headers: Record<string, string>, requestId: number) {
  const response = await request.get(`${apiUrl}/api/requests/${requestId}/attachments`, { headers });
  expect(response.status()).toBe(200);
  return (await response.json()) as { id: number; fileName: string; contentType: string; sizeBytes: number; uploadedByName: string }[];
}
