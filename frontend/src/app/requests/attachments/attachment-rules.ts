import { IconName } from '../../shared/ui/icon-names';

/** What the server allows. The same rules are read from the API; these are used until they arrive. */
export interface AttachmentRules {
  maxFileSizeBytes: number;
  maxFilesPerRequest: number;
  allowedExtensions: string[];
}

export const DEFAULT_ATTACHMENT_RULES: AttachmentRules = {
  maxFileSizeBytes: 5 * 1024 * 1024,
  maxFilesPerRequest: 5,
  allowedExtensions: ['png', 'jpg', 'jpeg', 'pdf', 'txt', 'log'],
};

const PNG = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];
const JPEG = [0xff, 0xd8, 0xff];
const PDF = [0x25, 0x50, 0x44, 0x46, 0x2d];
/** Enough to tell a text file from a program. The server reads the whole file again. */
const SNIFF_BYTES = 8192;

export function extensionOf(name: string): string {
  const dot = name.lastIndexOf('.');
  return dot < 0 ? '' : name.slice(dot + 1).toLowerCase();
}

export function formatSize(bytes: number): string {
  if (bytes < 1024) {
    return `${bytes} B`;
  }

  if (bytes >= 1024 * 1024) {
    return `${trim(bytes / (1024 * 1024))} MB`;
  }

  return `${trim(bytes / 1024)} KB`;
}

function trim(value: number): string {
  return value >= 10 ? Math.round(value).toString() : (Math.round(value * 10) / 10).toString();
}

export function iconFor(name: string): IconName {
  return ['png', 'jpg', 'jpeg'].includes(extensionOf(name)) ? 'image' : 'description';
}

function startsWith(bytes: Uint8Array, signature: number[]): boolean {
  return signature.every((value, index) => bytes[index] === value);
}

function looksLikeText(bytes: Uint8Array): boolean {
  if (
    bytes.length >= 2 &&
    ((bytes[0] === 0xff && bytes[1] === 0xfe) || (bytes[0] === 0xfe && bytes[1] === 0xff))
  ) {
    return true;
  }

  return bytes.every(
    (value) =>
      value !== 0 &&
      (value >= 0x20 ||
        value === 0x09 ||
        value === 0x0a ||
        value === 0x0c ||
        value === 0x0d ||
        value === 0x1b),
  );
}

/** True when the first bytes of the file are what its extension says they should be. */
export function matchesExtension(bytes: Uint8Array, extension: string): boolean {
  switch (extension) {
    case 'png':
      return startsWith(bytes, PNG);
    case 'jpg':
    case 'jpeg':
      return startsWith(bytes, JPEG);
    case 'pdf':
      return bytes.length >= PDF.length && findPdfHeader(bytes);
    case 'txt':
    case 'log':
      return looksLikeText(bytes);
    default:
      return false;
  }
}

function findPdfHeader(bytes: Uint8Array): boolean {
  const limit = Math.min(bytes.length, 1024) - PDF.length;
  for (let start = 0; start <= limit; start++) {
    if (PDF.every((value, index) => bytes[start + index] === value)) {
      return true;
    }
  }

  return false;
}

/** The reason a file is refused, or null when it may be attached. Checks the type, the size, that it is not empty, and its contents. */
export async function checkFile(file: File, rules: AttachmentRules): Promise<string | null> {
  const extension = extensionOf(file.name);
  if (!rules.allowedExtensions.includes(extension)) {
    return `Only ${rules.allowedExtensions.map((item) => item.toUpperCase()).join(', ')} files can be attached.`;
  }

  if (file.size === 0) {
    return 'The file is empty.';
  }

  if (file.size > rules.maxFileSizeBytes) {
    return `The file is larger than ${formatSize(rules.maxFileSizeBytes)}.`;
  }

  const head = new Uint8Array(await file.slice(0, SNIFF_BYTES).arrayBuffer());
  return matchesExtension(head, extension)
    ? null
    : `The contents do not match a .${extension} file.`;
}
