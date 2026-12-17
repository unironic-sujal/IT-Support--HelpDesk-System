import { HttpErrorResponse } from '@angular/common/http';

/** The error body every API failure uses: problem details plus traceId and field errors. */
export interface ApiProblem {
  title?: string;
  status?: number;
  detail?: string;
  traceId?: string;
  /** A short code for answers the app reacts to, such as password_change_required. */
  code?: string;
  errors?: Record<string, string[]>;
}

export function toApiProblem(error: unknown): ApiProblem {
  if (error instanceof HttpErrorResponse) {
    const body = error.error as ApiProblem | null;
    if (body && typeof body === 'object' && typeof body.status === 'number') {
      return body;
    }

    return {
      status: error.status,
      title: error.status === 0 ? 'Network error' : error.statusText,
      detail: error.status === 0 ? 'The server could not be reached.' : 'The request failed.',
    };
  }

  return { title: 'Unexpected error', detail: 'Something went wrong.' };
}