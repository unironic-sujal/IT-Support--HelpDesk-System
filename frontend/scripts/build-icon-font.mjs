// Builds public/fonts/material-symbols-outlined.woff2, a subset of Material Symbols that holds only the
// icons listed in src/app/shared/ui/icon-names.ts. Run `npm run icons` after changing that list and commit the result.
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const source = await readFile(resolve(root, 'src/app/shared/ui/icon-names.ts'), 'utf8');
const block = /ICON_NAMES = \[([\s\S]*?)\] as const/.exec(source);
if (!block) {
  throw new Error('Could not find the ICON_NAMES list.');
}

const names = [...block[1].matchAll(/'([a-z0-9_]+)'/g)].map((match) => match[1]).sort();
if (names.length === 0) {
  throw new Error('ICON_NAMES is empty.');
}

// A browser-like user agent makes Google Fonts answer with woff2.
const headers = {
  'User-Agent': 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36',
};
const cssUrl = `https://fonts.googleapis.com/css2?family=Material+Symbols+Outlined:wght,FILL@400,0&icon_names=${names.join(',')}&display=block`;
const css = await (await fetch(cssUrl, { headers })).text();
const fontUrl = /url\((https:[^)]+)\)/.exec(css)?.[1];
if (!fontUrl) {
  throw new Error(`Google Fonts did not return a font file:\n${css.slice(0, 300)}`);
}

const font = Buffer.from(await (await fetch(fontUrl, { headers })).arrayBuffer());
const target = resolve(root, 'public/fonts/material-symbols-outlined.woff2');
await mkdir(dirname(target), { recursive: true });
await writeFile(target, font);
console.log(`Wrote ${names.length} icons (${(font.length / 1024).toFixed(1)} KB) to public/fonts/material-symbols-outlined.woff2`);
