import { expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { validHardwareRequest } from '../support/data';
import { apiUrl, users, webUrl } from '../support/env';

const directives = (policy: string) =>
  Object.fromEntries(policy.split(';').map((part) => part.trim()).filter(Boolean).map((part) => [part.split(' ')[0], part.split(' ').slice(1).join(' ')]));

test.describe('API response headers', () => {
  test('every answer says nothing may be loaded from it, is not framed, and is not cached', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.104.50.1'));

    for (const [label, response] of [
      ['health', await request.get(`${apiUrl}/health`)],
      ['a signed-in answer', await request.get(`${apiUrl}/api/requests/mine`, { headers: ravi })],
      ['a refusal', await request.get(`${apiUrl}/api/requests/mine`)],
    ] as const) {
      const headers = response.headers();
      expect(headers['content-security-policy'], label).toBe("default-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; sandbox");
      expect(headers['x-content-type-options'], label).toBe('nosniff');
      expect(headers['x-frame-options'], label).toBe('DENY');
      expect(headers['referrer-policy'], label).toBe('no-referrer');
      expect(headers['cross-origin-opener-policy'], label).toBe('same-origin');
      expect(headers['cross-origin-resource-policy'], label).toBe('same-site');
      expect(headers['permissions-policy'], label).toContain('camera=()');
      expect(headers['cache-control'], label).toContain('no-store');
    }
  });

  test('the signed-in answer is never kept by a browser or a proxy', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.104.50.2'));

    const response = await request.get(`${apiUrl}/api/requests/mine`, { headers: ravi });

    expect(response.headers()['cache-control']).toBe('no-store');
    expect(response.headers()['pragma']).toBe('no-cache');
  });
});

test.describe('Web app response headers (nginx)', () => {
  test('the page carries a strict policy: scripts only from this site, no inline code, no eval, no framing', async ({ request }) => {
    const response = await request.get(`${webUrl}/`);
    const policy = response.headers()['content-security-policy'];
    const rules = directives(policy);

    expect(rules['default-src']).toBe("'self'");
    expect(rules['script-src']).toBe("'self'");
    expect(rules['style-src']).toMatch(/^'self' 'nonce-[0-9a-f]{32}'$/);
    expect(rules['connect-src']).toBe("'self'");
    expect(rules['object-src']).toBe("'none'");
    expect(rules['base-uri']).toBe("'self'");
    expect(rules['frame-ancestors']).toBe("'none'");
    expect(rules['form-action']).toBe("'self'");
    expect(policy).not.toContain('unsafe-inline');
    expect(policy).not.toContain('unsafe-eval');
    expect(policy).not.toMatch(/https?:\/\//);

    const headers = response.headers();
    expect(headers['x-content-type-options']).toBe('nosniff');
    expect(headers['x-frame-options']).toBe('DENY');
    expect(headers['referrer-policy']).toBe('no-referrer');
    expect(headers['cross-origin-opener-policy']).toBe('same-origin');
    expect(headers['cross-origin-resource-policy']).toBe('same-origin');
    expect(headers['cache-control']).toBe('no-store');
    expect(headers['server']).toBe('nginx');
  });

  test('the nonce in the policy is the one on the page, differs on every load, and nothing runs inline', async ({ request }) => {
    const first = await request.get(`${webUrl}/`);
    const nonceOf = (policy: string) => /'nonce-([0-9a-f]{32})'/.exec(policy)![1];
    const nonce = nonceOf(first.headers()['content-security-policy']);
    const html = await first.text();

    expect(html).toContain(`ngcspnonce="${nonce}"`);
    expect(html).toContain(`nonce="${nonce}"`);
    expect(html).not.toContain('__CSP_NONCE__');
    expect(html).not.toMatch(/<script(?![^>]*\bsrc=)[^>]*>/);
    expect(html).not.toMatch(/<style[\s>]/);
    expect(html).not.toMatch(/\son[a-z]+=/i);

    const second = await request.get(`${webUrl}/`);
    expect(nonceOf(second.headers()['content-security-policy'])).not.toBe(nonce);
  });

  test('a deep link opens the same page with the same protection', async ({ request }) => {
    const response = await request.get(`${webUrl}/requests/123`);

    expect(response.status()).toBe(200);
    expect(response.headers()['content-security-policy']).toContain("script-src 'self'");
    expect(response.headers()['cache-control']).toBe('no-store');
    expect(await response.text()).not.toContain('__CSP_NONCE__');
  });

  test('files with a hash in their name are kept for a year, and the page that names them is not kept at all', async ({ request }) => {
    const html = await (await request.get(`${webUrl}/`)).text();
    const script = /src="(main-[A-Z0-9]+\.js)"/.exec(html)![1];
    const stylesheet = /href="(styles-[A-Z0-9]+\.css)"/.exec(html)![1];

    for (const file of [script, stylesheet]) {
      const response = await request.get(`${webUrl}/${file}`);
      expect(response.status(), file).toBe(200);
      expect(response.headers()['cache-control'], file).toBe('public, max-age=31536000, immutable');
      expect(response.headers()['x-content-type-options'], file).toBe('nosniff');
    }
  });

  test('the theme script has no hash in its name, so the browser is told to ask for it again each time', async ({ request }) => {
    const response = await request.get(`${webUrl}/theme-init.js`);

    expect(response.status()).toBe(200);
    expect(response.headers()['content-type']).toContain('javascript');
    expect(response.headers()['cache-control']).toBe('no-cache');
    expect(response.headers()['content-security-policy']).toContain("script-src 'self'");
  });

  test('an API address that ends like a file is still answered by the API (which asks for a sign-in first), not by the web files', async ({ request }) => {
    const response = await request.get(`${webUrl}/api/not-a-real-endpoint.css`);

    expect(response.status()).toBe(401);
    expect(response.headers()['content-type'] ?? '').not.toContain('text/html');
    expect(response.headers()['content-security-policy']).toContain("default-src 'none'");
  });
});

test.describe('Uploading through the web app', () => {
  test('a 3 MB file passes nginx and is saved, and a body over 30 MB is refused', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.104.51.1'));
    const created = await request.post(`${apiUrl}/api/requests`, { headers: ravi, data: validHardwareRequest(`Upload through nginx ${Date.now()}`) });
    const { id } = (await created.json()) as { id: number };

    const upload = (bytes: number) => {
      const form = new FormData();
      form.append('files', new Blob([new Uint8Array(Buffer.alloc(bytes, 'a'))], { type: 'text/plain' }), 'big.log');
      return request.post(`${webUrl}/api/requests/${id}/attachments`, { headers: ravi, multipart: form });
    };

    const saved = await upload(3 * 1024 * 1024);
    expect(saved.status(), await saved.text()).toBe(201);
    expect(((await saved.json()) as { sizeBytes: number }[])[0].sizeBytes).toBe(3 * 1024 * 1024);

    expect((await upload(31 * 1024 * 1024)).status()).toBe(413);
  });

  test('the size room is only for attachments: another endpoint still refuses a large body', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.104.51.2'));

    const response = await request.post(`${webUrl}/api/requests`, { headers: { ...ravi, 'content-type': 'application/json' }, data: JSON.stringify({ title: 'x'.repeat(2 * 1024 * 1024) }) });

    expect(response.status()).toBe(413);
  });
});
