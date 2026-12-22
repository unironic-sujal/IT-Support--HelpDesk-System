import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { AttachmentsService } from '../../core/api/attachments.service';
import { Attachment } from '../../core/api/requests.models';
import { Notifier } from '../../core/ui/notifier';
import { AttachmentsCard } from './attachments-card';
import { DEFAULT_ATTACHMENT_RULES } from './attachment-rules';

const items: Attachment[] = [
  { id: 1, fileName: 'dock-diag.log', contentType: 'text/plain', sizeBytes: 142 * 1024, uploadedByName: 'Ravi Requester', createdAt: '2026-12-08T14:30:00Z', canRemove: true },
  { id: 2, fileName: 'display-settings.png', contentType: 'image/png', sizeBytes: 384 * 1024, uploadedByName: 'Sam Assignee', createdAt: '2026-12-09T09:00:00Z', canRemove: false },
];

const find = (element: HTMLElement, id: string) => element.querySelector(`[data-testid="${id}"]`);
const findAll = (element: HTMLElement, id: string) => Array.from(element.querySelectorAll(`[data-testid="${id}"]`));

async function render(service: Partial<AttachmentsService>, canAttach = false) {
  await TestBed.configureTestingModule({
    imports: [AttachmentsCard],
    providers: [{ provide: AttachmentsService, useValue: { rules: signal(DEFAULT_ATTACHMENT_RULES), loadRules: () => undefined, ...service } }],
  }).compileComponents();

  const fixture: ComponentFixture<AttachmentsCard> = TestBed.createComponent(AttachmentsCard);
  fixture.componentRef.setInput('requestId', 12);
  fixture.componentRef.setInput('canAttach', canAttach);
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
  return { fixture, element: fixture.nativeElement as HTMLElement };
}

describe('AttachmentsCard', () => {
  it('lists the files with size, who added them and when, and counts them', async () => {
    const { element } = await render({ list: () => of(items) });

    expect(find(element, 'attachments-count-text')?.textContent?.trim()).toBe('2');
    const rows = findAll(element, 'attachment-item');
    expect(rows).toHaveLength(2);
    expect(rows[0].textContent).toContain('dock-diag.log');
    expect(rows[0].textContent).toContain('142 KB · Ravi Requester · 8 Dec 2026');
    expect(rows[1].textContent).toContain('384 KB · Sam Assignee · 9 Dec 2026');
  });

  it('says when there are no files, and offers no upload to someone who may not add any', async () => {
    const { element } = await render({ list: () => of([]) });

    expect(find(element, 'attachments-empty-text')).not.toBeNull();
    expect(find(element, 'attachment-picker')).toBeNull();
  });

  it('downloads through the API when a file is clicked', async () => {
    const download = vi.fn(() => of(new Blob(['x'])));
    const { element, fixture } = await render({ list: () => of(items), download });

    (findAll(element, 'attachment-download-btn')[1] as HTMLButtonElement).click();
    fixture.detectChanges();

    expect(download).toHaveBeenCalledWith(12, items[1]);
  });

  it('shows why a download failed', async () => {
    const download = () => throwError(() => new HttpErrorResponse({ status: 404, error: { status: 404, detail: 'The file is no longer available.' } }));
    const { element, fixture } = await render({ list: () => of(items), download });

    (findAll(element, 'attachment-download-btn')[0] as HTMLButtonElement).click();
    fixture.detectChanges();

    expect(find(element, 'attachments-download-error-text')?.textContent).toContain('no longer available');
  });

  it('offers the picker to someone who may add files, uploads, and shows the new list', async () => {
    const added: Attachment[] = [...items, { id: 3, fileName: 'new.png', contentType: 'image/png', sizeBytes: 11, uploadedByName: 'Ravi Requester', createdAt: '2026-12-10T10:00:00Z', canRemove: true }];
    const upload = vi.fn(() => of(added));
    const { element, fixture } = await render({ list: () => of(items), upload }, true);
    const changed = vi.fn();
    fixture.componentInstance.changed.subscribe(changed);

    expect(find(element, 'attachment-picker')).not.toBeNull();
    expect(find(element, 'attachments-upload-btn')).toBeNull();

    const file = new File([new Uint8Array([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 1])], 'new.png');
    fixture.componentInstance['pending'].set([file]);
    fixture.detectChanges();
    (find(element, 'attachments-upload-btn') as HTMLButtonElement).click();
    fixture.detectChanges();

    expect(upload).toHaveBeenCalledWith(12, [file]);
    expect(findAll(element, 'attachment-item')).toHaveLength(3);
    expect(find(element, 'attachments-upload-btn')).toBeNull();
    expect(TestBed.inject(Notifier).toasts()[0].message).toBe('The file was attached.');
    expect(changed).toHaveBeenCalledTimes(1);
  });

  it('keeps the chosen files and shows the server message when the upload is refused', async () => {
    const upload = () =>
      throwError(() => new HttpErrorResponse({ status: 400, error: { status: 400, title: 'Validation failed', errors: { files: ['virus.png: The contents do not match a .png file.'] } } }));
    const { element, fixture } = await render({ list: () => of(items), upload }, true);

    fixture.componentInstance['pending'].set([new File([new Uint8Array([1])], 'virus.png')]);
    fixture.detectChanges();
    (find(element, 'attachments-upload-btn') as HTMLButtonElement).click();
    fixture.detectChanges();

    expect(find(element, 'attachments-error-text')?.textContent).toContain('The contents do not match');
    expect(find(element, 'attachments-upload-btn')).not.toBeNull();
  });

  it('offers Remove only on the files the server says this person may remove', async () => {
    const { element } = await render({ list: () => of(items) });

    const rows = findAll(element, 'attachment-item');
    expect(rows[0].querySelector('[data-testid="attachment-remove-btn"]')).not.toBeNull();
    expect(rows[1].querySelector('[data-testid="attachment-remove-btn"]')).toBeNull();
    expect(rows[0].querySelector('[data-testid="attachment-remove-btn"]')?.getAttribute('aria-label')).toBe('Remove dock-diag.log');
  });

  it('asks first; Cancel keeps the file and removes nothing', async () => {
    const remove = vi.fn(() => of(undefined));
    const { element, fixture } = await render({ list: () => of(items), remove });
    expect(find(element, 'attachment-remove-dialog')).toBeNull();

    (find(element, 'attachment-remove-btn') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(find(element, 'attachment-remove-message-text')?.textContent).toContain('dock-diag.log');
    (find(element, 'attachment-remove-cancel-btn') as HTMLButtonElement).click();
    fixture.detectChanges();

    expect(find(element, 'attachment-remove-dialog')).toBeNull();
    expect(remove).not.toHaveBeenCalled();
    expect(findAll(element, 'attachment-item')).toHaveLength(2);
  });

  it('removes the file once confirmed: it leaves the list, the count drops, a notice shows and the page is told', async () => {
    const remove = vi.fn(() => of(undefined));
    const { element, fixture } = await render({ list: () => of(items), remove });
    const changed = vi.fn();
    fixture.componentInstance.changed.subscribe(changed);

    (find(element, 'attachment-remove-btn') as HTMLButtonElement).click();
    fixture.detectChanges();
    (find(element, 'attachment-remove-confirm-btn') as HTMLButtonElement).click();
    fixture.detectChanges();

    expect(remove).toHaveBeenCalledWith(12, 1);
    expect(find(element, 'attachment-remove-dialog')).toBeNull();
    expect(findAll(element, 'attachment-name-text').map((name) => name.textContent)).toEqual(['display-settings.png']);
    expect(find(element, 'attachments-count-text')?.textContent?.trim()).toBe('1');
    expect(TestBed.inject(Notifier).toasts()[0].message).toBe('The file was removed.');
    expect(changed).toHaveBeenCalledTimes(1);
  });

  it('keeps the file and says why when the server refuses the removal', async () => {
    const remove = () =>
      throwError(() => new HttpErrorResponse({ status: 409, error: { status: 409, detail: 'A resolved request cannot lose files. Reopen it first, or ask an Admin to remove this one.' } }));
    const { element, fixture } = await render({ list: () => of(items), remove });
    const changed = vi.fn();
    fixture.componentInstance.changed.subscribe(changed);

    (find(element, 'attachment-remove-btn') as HTMLButtonElement).click();
    fixture.detectChanges();
    (find(element, 'attachment-remove-confirm-btn') as HTMLButtonElement).click();
    fixture.detectChanges();

    expect(find(element, 'attachment-remove-error-text')?.textContent).toContain('Reopen it first');
    expect(findAll(element, 'attachment-item')).toHaveLength(2);
    expect(changed).not.toHaveBeenCalled();
  });
});
