import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { describe, expect, it, vi } from 'vitest';
import { AttachmentsService } from '../../core/api/attachments.service';
import { AttachmentPicker } from './attachment-picker';
import { DEFAULT_ATTACHMENT_RULES } from './attachment-rules';

const png = new Uint8Array(new ArrayBuffer(11)); png.set([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 1, 2, 3]);
const make = (name: string, bytes: Uint8Array<ArrayBuffer> = png, modified = 1) => new File([bytes], name, { lastModified: modified });
const find = (element: HTMLElement, id: string) => element.querySelector(`[data-testid="${id}"]`);
const findAll = (element: HTMLElement, id: string) => Array.from(element.querySelectorAll(`[data-testid="${id}"]`));

async function render(existing = 0) {
  const loadRules = vi.fn();
  await TestBed.configureTestingModule({
    imports: [AttachmentPicker],
    providers: [{ provide: AttachmentsService, useValue: { rules: signal(DEFAULT_ATTACHMENT_RULES), loadRules } }],
  }).compileComponents();

  const fixture: ComponentFixture<AttachmentPicker> = TestBed.createComponent(AttachmentPicker);
  fixture.componentRef.setInput('existingCount', existing);
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;

  async function choose(...files: File[]) {
    const input = find(element, 'attachment-picker-input') as HTMLInputElement;
    Object.defineProperty(input, 'files', { value: files, configurable: true });
    input.dispatchEvent(new Event('change'));
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(findAll(element, 'attachment-picker-file').length + findAll(element, 'attachment-picker-error-text').length).toBeGreaterThan(0);
    });
  }

  return { fixture, element, choose, loadRules };
}

describe('AttachmentPicker', () => {
  it('asks for the rules, shows them, and counts from zero', async () => {
    const { element, loadRules } = await render();

    expect(loadRules).toHaveBeenCalled();
    expect(find(element, 'attachment-picker-rules-text')?.textContent).toContain('Up to 5 files, 5 MB each · png, jpg, jpeg, pdf, txt, log');
    expect(find(element, 'attachment-picker-count-text')?.textContent?.trim()).toBe('0 / 5');
  });

  it('lists a good file and lets it be removed', async () => {
    const { element, fixture, choose } = await render();

    await choose(make('screen.png'));
    expect(find(element, 'attachment-picker-file-name-text')?.textContent).toBe('screen.png');
    expect(find(element, 'attachment-picker-count-text')?.textContent?.trim()).toBe('1 / 5');
    expect(fixture.componentInstance.files()).toHaveLength(1);

    (find(element, 'attachment-picker-remove-btn') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(findAll(element, 'attachment-picker-file')).toHaveLength(0);
    expect(fixture.componentInstance.files()).toHaveLength(0);
  });

  it('keeps the good files and says why each bad one was refused', async () => {
    const { element, choose, fixture } = await render();

    await choose(make('good.png'), make('virus.png', new Uint8Array([0x4d, 0x5a, 0, 0])), make('tool.exe'), make('empty.txt', new Uint8Array()));

    expect(fixture.componentInstance.files().map((item) => item.name)).toEqual(['good.png']);
    const errors = findAll(element, 'attachment-picker-error-text').map((item) => item.textContent?.trim());
    expect(errors).toEqual([
      'virus.png: The contents do not match a .png file.',
      'tool.exe: Only PNG, JPG, JPEG, PDF, TXT, LOG files can be attached.',
      'empty.txt: The file is empty.',
    ]);
  });

  it('does not add the same file twice', async () => {
    const { element, choose, fixture } = await render();

    await choose(make('screen.png'));
    await choose(make('screen.png'));

    expect(fixture.componentInstance.files()).toHaveLength(1);
    expect(findAll(element, 'attachment-picker-error-text')[0].textContent).toContain('already chosen');
  });

  it('stops at the limit, counting the files the request already has', async () => {
    const { element, choose, fixture } = await render(3);

    await choose(make('1.png', png, 1), make('2.png', png, 2), make('3.png', png, 3));

    expect(fixture.componentInstance.files().map((item) => item.name)).toEqual(['1.png', '2.png']);
    expect(find(element, 'attachment-picker-count-text')?.textContent?.trim()).toBe('5 / 5');
    expect(findAll(element, 'attachment-picker-error-text')[0].textContent).toContain('3.png: a request can have at most 5 files.');
    expect((find(element, 'attachment-picker-input') as HTMLInputElement).disabled).toBe(true);
    expect(find(element, 'attachment-picker-drop')?.textContent).toContain('The limit of files is reached');
  });

  it('takes files dropped on the zone', async () => {
    const { element, fixture } = await render();
    const drop = new Event('drop', { cancelable: true });
    Object.defineProperty(drop, 'dataTransfer', { value: { files: [make('dropped.png')] } });

    find(element, 'attachment-picker-drop')!.dispatchEvent(drop);
    await vi.waitFor(() => expect(fixture.componentInstance.files()).toHaveLength(1));

    expect(drop.defaultPrevented).toBe(true);
  });
});
