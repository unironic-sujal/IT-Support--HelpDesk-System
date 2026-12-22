import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it, vi } from 'vitest';
import { environment } from '../../../environments/environment';
import { AttachmentsService } from './attachments.service';

function setup() {
  TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
  return {
    service: TestBed.inject(AttachmentsService),
    http: TestBed.inject(HttpTestingController),
  };
}

describe('AttachmentsService', () => {
  it('removes a file with a DELETE on that file of that request', () => {
    const { service, http } = setup();
    const done = vi.fn();

    service.remove(12, 7).subscribe(done);

    const call = http.expectOne(`${environment.apiBaseUrl}/api/requests/12/attachments/7`);
    expect(call.request.method).toBe('DELETE');
    call.flush(null, { status: 204, statusText: 'No Content' });
    expect(done).toHaveBeenCalledTimes(1);
    http.verify();
  });
});
