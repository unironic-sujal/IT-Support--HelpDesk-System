import { describe, expect, it } from 'vitest';
import { DEFAULT_ATTACHMENT_RULES, checkFile, extensionOf, formatSize, iconFor, matchesExtension } from './attachment-rules';

const png = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 1, 2, 3];
const jpeg = [0xff, 0xd8, 0xff, 0xe0, 0, 0x10];
const pdf = Array.from('%PDF-1.7\n', (char) => char.charCodeAt(0));
const exe = [0x4d, 0x5a, 0x90, 0x00];
const text = (value: string) => Array.from(new TextEncoder().encode(value));
const file = (name: string, bytes: number[] | Uint8Array) => new File([new Uint8Array(bytes)], name);

describe('attachment rules', () => {
  it('reads the extension in lower case, or nothing', () => {
    expect(extensionOf('Dock-Diag.LOG')).toBe('log');
    expect(extensionOf('archive.tar.gz')).toBe('gz');
    expect(extensionOf('noextension')).toBe('');
  });

  it('writes sizes the way the design does', () => {
    expect(formatSize(142 * 1024)).toBe('142 KB');
    expect(formatSize(384 * 1024)).toBe('384 KB');
    expect(formatSize(1536)).toBe('1.5 KB');
    expect(formatSize(5 * 1024 * 1024)).toBe('5 MB');
    expect(formatSize(11)).toBe('11 B');
    expect(formatSize(1023)).toBe('1023 B');
  });

  it('shows an image icon for pictures and a document icon for the rest', () => {
    expect(iconFor('screen.PNG')).toBe('image');
    expect(iconFor('dock.log')).toBe('description');
  });

  it('recognises each allowed type by its first bytes', () => {
    expect(matchesExtension(new Uint8Array(png), 'png')).toBe(true);
    expect(matchesExtension(new Uint8Array(jpeg), 'jpg')).toBe(true);
    expect(matchesExtension(new Uint8Array(jpeg), 'jpeg')).toBe(true);
    expect(matchesExtension(new Uint8Array(pdf), 'pdf')).toBe(true);
    expect(matchesExtension(new Uint8Array(text('2026-12-01 ERROR disk full\r\n')), 'log')).toBe(true);
    expect(matchesExtension(new Uint8Array(text('\u001b[31mfailed\u001b[0m')), 'txt')).toBe(true);
  });

  it('refuses a program named like an allowed file, and a real file under the wrong extension', () => {
    for (const extension of ['png', 'jpg', 'pdf', 'txt', 'log']) {
      expect(matchesExtension(new Uint8Array(exe), extension)).toBe(false);
    }
    expect(matchesExtension(new Uint8Array(png), 'jpg')).toBe(false);
    expect(matchesExtension(new Uint8Array(jpeg), 'png')).toBe(false);
    expect(matchesExtension(new Uint8Array([0x68, 0x69, 0x00]), 'txt')).toBe(false);
    expect(matchesExtension(new Uint8Array(text('<html>')), 'html')).toBe(false);
  });

  it('accepts a good file', async () => {
    expect(await checkFile(file('screen.png', png), DEFAULT_ATTACHMENT_RULES)).toBeNull();
  });

  it('says why a file is refused', async () => {
    const rules = DEFAULT_ATTACHMENT_RULES;

    expect(await checkFile(file('tool.exe', exe), rules)).toBe('Only PNG, JPG, JPEG, PDF, TXT, LOG files can be attached.');
    expect(await checkFile(file('noextension', png), rules)).toContain('Only PNG');
    expect(await checkFile(file('empty.txt', []), rules)).toBe('The file is empty.');
    expect(await checkFile(file('big.txt', new Uint8Array(rules.maxFileSizeBytes + 1).fill(97)), rules)).toBe('The file is larger than 5 MB.');
    expect(await checkFile(file('virus.png', exe), rules)).toBe('The contents do not match a .png file.');
  });

  it('accepts a file of exactly the largest size', async () => {
    const rules = DEFAULT_ATTACHMENT_RULES;

    expect(await checkFile(file('max.txt', new Uint8Array(rules.maxFileSizeBytes).fill(97)), rules)).toBeNull();
  });
});
