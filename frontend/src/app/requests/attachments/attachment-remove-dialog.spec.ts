import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Subject, of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { AttachmentsService } from '../../core/api/attachments.service';
import { Attachment } from '../../core/api/requests.models';
import { AttachmentRemoveDialog } from './attachment-remove-dialog';

const file: Attachment = {
  id: 7,
  fileName: 'password-on-screen.png',
  contentType: 'image/png',
  sizeBytes: 2048,
  uploadedByName: 'Ravi Requester',
  createdAt: '2026-12-08T14:30:00Z',
  canRemove: true,
};

const find = (element: HTMLElement, id: string) => element.querySelector(`[data-testid="${id}"]`);

async function render(remove: AttachmentsService['remove']) {
  await TestBed.configureTestingModule({
    imports: [AttachmentRemoveDialog],
    providers: [{ provide: AttachmentsService, useValue: { remove } }],
  }).compileComponents();

  const fixture: ComponentFixture<AttachmentRemoveDialog> =
    TestBed.createComponent(AttachmentRemoveDialog);
  fixture.componentRef.setInput('requestId', 12);
  fixture.componentRef.setInput('attachment', file);
  const done = vi.fn();
  const closed = vi.fn();
  fixture.componentInstance.done.subscribe(done);
  fixture.componentInstance.closed.subscribe(closed);
  fixture.detectChanges();
  return { fixture, element: fixture.nativeElement as HTMLElement, done, closed };
}

const click = (fixture: ComponentFixture<unknown>, id: string) => {
  (find(fixture.nativeElement as HTMLElement, id) as HTMLButtonElement).click();
  fixture.detectChanges();
};

describe('AttachmentRemoveDialog', () => {
  it('names the file and says it is deleted for good and that the history keeps a line', async () => {
    const { element } = await render(() => of(undefined));

    expect(find(element, 'attachment-remove-title-text')?.textContent).toContain(
      'Remove this file?',
    );
    const message = find(element, 'attachment-remove-message-text')?.textContent ?? '';
    expect(message).toContain('password-on-screen.png');
    expect(message).toContain('deleted for good');
    expect(message).toContain('request history');
  });

  it('removes the file through the API and reports it done', async () => {
    const remove = vi.fn(() => of(undefined));
    const { fixture, done, closed } = await render(remove);

    click(fixture, 'attachment-remove-confirm-btn');

    expect(remove).toHaveBeenCalledWith(12, 7);
    expect(done).toHaveBeenCalledTimes(1);
    expect(closed).not.toHaveBeenCalled();
  });

  it('closes without removing on Cancel, on the close button and on Escape', async () => {
    const remove = vi.fn(() => of(undefined));
    const { fixture, closed } = await render(remove);

    click(fixture, 'attachment-remove-cancel-btn');
    click(fixture, 'attachment-remove-close-btn');
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));

    expect(closed).toHaveBeenCalledTimes(3);
    expect(remove).not.toHaveBeenCalled();
  });

  it('shows the server message when it is refused, and stays open', async () => {
    const remove = () =>
      throwError(
        () =>
          new HttpErrorResponse({
            status: 403,
            error: {
              status: 403,
              detail: 'Only the person who added a file, or an Admin, can remove it.',
            },
          }),
      );
    const { fixture, element, done } = await render(remove);

    click(fixture, 'attachment-remove-confirm-btn');

    expect(find(element, 'attachment-remove-error-text')?.textContent).toContain(
      'Only the person who added a file',
    );
    expect(done).not.toHaveBeenCalled();
  });

  it('counts a file that is already gone as removed', async () => {
    const remove = () =>
      throwError(
        () =>
          new HttpErrorResponse({
            status: 404,
            error: { status: 404, detail: 'Attachment not found.' },
          }),
      );
    const { fixture, done } = await render(remove);

    click(fixture, 'attachment-remove-confirm-btn');

    expect(done).toHaveBeenCalledTimes(1);
  });

  it('cannot be confirmed twice or closed while the removal is under way', async () => {
    const pending = new Subject<void>();
    const remove = vi.fn(() => pending);
    const { fixture, element, closed } = await render(remove);

    click(fixture, 'attachment-remove-confirm-btn');
    click(fixture, 'attachment-remove-confirm-btn');
    click(fixture, 'attachment-remove-cancel-btn');

    expect(remove).toHaveBeenCalledTimes(1);
    expect(closed).not.toHaveBeenCalled();
    expect(find(element, 'attachment-remove-confirm-btn')?.textContent).toContain('Removing');
    expect((find(element, 'attachment-remove-confirm-btn') as HTMLButtonElement).disabled).toBe(
      true,
    );
  });
});
