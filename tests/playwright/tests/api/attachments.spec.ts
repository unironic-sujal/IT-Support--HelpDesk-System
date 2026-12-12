import { expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { EXE, LOG, PNG, listFiles, uploadFiles } from '../support/files';
import { SubCategory } from '../support/data';
import { apiUrl, users } from '../support/env';
import { changeStatus, raiseAssigned } from '../support/workflow';

function isoDate(daysFromToday: number): string {
  const date = new Date();
  date.setUTCDate(date.getUTCDate() + daysFromToday);
  return date.toISOString().slice(0, 10);
}

test.describe('attaching files', () => {
  test('the requester attaches a screenshot and a log; both are listed and download unchanged', async ({ request }) => {
    const s = await raiseAssigned(request, '10.100.50');

    const response = await uploadFiles(request, s.requester, s.id, [
      { name: 'display-settings.png', buffer: PNG, mimeType: 'image/png' },
      { name: 'dock-diag.log', buffer: LOG, mimeType: 'text/plain' },
    ]);
    expect(response.status()).toBe(201);
    const list = (await response.json()) as { id: number; fileName: string; contentType: string; sizeBytes: number; uploadedByName: string }[];

    expect(list.map((item) => item.fileName)).toEqual(['display-settings.png', 'dock-diag.log']);
    expect(list.map((item) => item.contentType)).toEqual(['image/png', 'text/plain']);
    expect(list[0]).toMatchObject({ sizeBytes: PNG.length, uploadedByName: 'Ravi Requester' });
    expect(JSON.stringify(list)).not.toContain('storedFileName');

    const download = await request.get(`${apiUrl}/api/requests/${s.id}/attachments/${list[0].id}`, { headers: s.assignee });
    expect(download.status()).toBe(200);
    expect(Buffer.from(await download.body()).equals(PNG)).toBe(true);
    expect(download.headers()['content-type']).toBe('image/png');
    expect(download.headers()['content-disposition']).toMatch(/^attachment;/);
    expect(download.headers()['content-disposition']).toContain('display-settings.png');
    expect(download.headers()['x-content-type-options']).toBe('nosniff');
    expect(download.headers()['cache-control']).toContain('no-store');
  });

  test('the type is judged from the contents: a program renamed .png is refused and nothing is stored', async ({ request }) => {
    const s = await raiseAssigned(request, '10.100.51');

    const response = await uploadFiles(request, s.requester, s.id, [
      { name: 'good.png', buffer: PNG, mimeType: 'image/png' },
      { name: 'virus.png', buffer: EXE, mimeType: 'image/png' },
    ]);

    expect(response.status()).toBe(400);
    const body = (await response.json()) as { errors: { files: string[] } };
    expect(body.errors.files).toEqual(['virus.png: The contents do not match a .png file.']);
    expect(await listFiles(request, s.requester, s.id)).toEqual([]);
  });

  test('a type that is not allowed, an empty file and a file over 5 MB are each refused with a clear message', async ({ request }) => {
    const s = await raiseAssigned(request, '10.100.52');

    const exe = await uploadFiles(request, s.requester, s.id, [{ name: 'tool.exe', buffer: EXE }]);
    expect(exe.status()).toBe(400);
    expect(((await exe.json()) as { errors: { files: string[] } }).errors.files[0]).toContain('Only PNG, JPG, JPEG, PDF, TXT, LOG files can be attached.');

    const empty = await uploadFiles(request, s.requester, s.id, [{ name: 'empty.txt', buffer: Buffer.alloc(0) }]);
    expect(empty.status()).toBe(400);
    expect(((await empty.json()) as { errors: { files: string[] } }).errors.files).toEqual(['empty.txt: The file is empty.']);

    const big = await uploadFiles(request, s.requester, s.id, [{ name: 'big.txt', buffer: Buffer.alloc(5 * 1024 * 1024 + 1, 'a') }]);
    expect(big.status()).toBe(400);
    expect(((await big.json()) as { errors: { files: string[] } }).errors.files).toEqual(['big.txt: The file is larger than 5 MB.']);

    const exact = await uploadFiles(request, s.requester, s.id, [{ name: 'max.txt', buffer: Buffer.alloc(5 * 1024 * 1024, 'a') }]);
    expect(exact.status()).toBe(201);
  });

  test('at most five files per request', async ({ request }) => {
    const s = await raiseAssigned(request, '10.100.53');
    const four = Array.from({ length: 4 }, (_, index) => ({ name: `shot-${index}.png`, buffer: PNG }));
    expect((await uploadFiles(request, s.requester, s.id, four)).status()).toBe(201);

    const tooMany = await uploadFiles(request, s.requester, s.id, [
      { name: 'five.png', buffer: PNG },
      { name: 'six.png', buffer: PNG },
    ]);
    expect(tooMany.status()).toBe(400);
    expect(((await tooMany.json()) as { errors: { files: string[] } }).errors.files).toEqual(['A request can have at most 5 files. This one has 4 already.']);
    expect(await listFiles(request, s.requester, s.id)).toHaveLength(4);

    expect((await uploadFiles(request, s.requester, s.id, [{ name: 'five.png', buffer: PNG }])).status()).toBe(201);
  });

  test('a crafted file name cannot leave the storage folder and is shown cleaned', async ({ request }) => {
    const s = await raiseAssigned(request, '10.100.54');

    const response = await uploadFiles(request, s.requester, s.id, [{ name: '../../../etc/notes.txt', buffer: LOG }]);
    expect(response.status()).toBe(201);
    const [item] = (await response.json()) as { id: number; fileName: string }[];
    expect(item.fileName).toBe('notes.txt');

    const download = await request.get(`${apiUrl}/api/requests/${s.id}/attachments/${item.id}`, { headers: s.requester });
    expect(download.headers()['content-disposition']).toContain('notes.txt');
    expect(download.headers()['content-disposition']).not.toContain('..');
  });

  test('there is no public link to a file', async ({ request }) => {
    const s = await raiseAssigned(request, '10.100.55');
    const [item] = (await (await uploadFiles(request, s.requester, s.id, [{ name: 'a.png', buffer: PNG }])).json()) as { id: number }[];

    // No static route exists for the storage folder: a guess at a path is refused (401 by the default policy, or 404), never served.
    expect([401, 404]).toContain((await request.get(`${apiUrl}/uploads/a.png`)).status());
    expect([401, 404]).toContain((await request.get(`${apiUrl}/uploads/a.png`, { headers: s.admin })).status());
    expect((await request.get(`${apiUrl}/api/requests/${s.id}/attachments/${item.id}`)).status()).toBe(401);
    expect((await request.get(`${apiUrl}/api/requests/${s.id}/attachments`)).status()).toBe(401);
    expect((await request.get(`${apiUrl}/api/attachments/rules`)).status()).toBe(401);
  });
});

test.describe('who can see and add files', () => {
  test('another requester, and an Assignee who does not have the request, get 404 for everything', async ({ request }) => {
    const s = await raiseAssigned(request, '10.100.56');
    const [item] = (await (await uploadFiles(request, s.requester, s.id, [{ name: 'a.png', buffer: PNG }])).json()) as { id: number }[];
    const priya = bearer(await loginAs(request, users.otherRequester, '10.100.56.9'));
    const other = bearer(await loginAs(request, { email: s.assigneeName.startsWith('Sam') ? 'neha.assignee@helpdesk.local' : 'sam.assignee@helpdesk.local', password: users.assignee.password }, '10.100.56.8'));

    for (const headers of [priya, other]) {
      expect((await request.get(`${apiUrl}/api/requests/${s.id}/attachments`, { headers })).status()).toBe(404);
      expect((await request.get(`${apiUrl}/api/requests/${s.id}/attachments/${item.id}`, { headers })).status()).toBe(404);
      expect((await uploadFiles(request, headers, s.id, [{ name: 'b.png', buffer: PNG }])).status()).toBe(404);
    }
  });

  test('the Assignee and an Admin can add files, and each is named as the uploader', async ({ request }) => {
    const s = await raiseAssigned(request, '10.100.57');

    expect((await uploadFiles(request, s.assignee, s.id, [{ name: 'from-assignee.png', buffer: PNG }])).status()).toBe(201);
    expect((await uploadFiles(request, s.admin, s.id, [{ name: 'from-admin.log', buffer: LOG }])).status()).toBe(201);

    const list = await listFiles(request, s.requester, s.id);
    expect(list.map((item) => `${item.fileName} by ${item.uploadedByName}`)).toEqual([`from-assignee.png by ${s.assigneeName}`, 'from-admin.log by Asha Admin']);
  });

  test('the approver can read and download the files of a request they decide, but cannot add any', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.100.58.1'));
    const meera = bearer(await loginAs(request, users.manager, '10.100.58.2'));
    const created = await request.post(`${apiUrl}/api/requests`, {
      headers: ravi,
      data: {
        title: `VPN with evidence ${Date.now()}`,
        description: 'I need to work from the client site next quarter.',
        subCategoryId: SubCategory.Vpn,
        vpnStartDate: isoDate(7),
        vpnDurationMonths: 3,
        vpnReason: 'Client project that needs the internal systems.',
      },
    });
    const { id } = (await created.json()) as { id: number };
    const [item] = (await (await uploadFiles(request, ravi, id, [{ name: 'contract.png', buffer: PNG }])).json()) as { id: number }[];

    expect(await listFiles(request, meera, id)).toHaveLength(1);
    expect((await request.get(`${apiUrl}/api/requests/${id}/attachments/${item.id}`, { headers: meera })).status()).toBe(200);
    expect((await uploadFiles(request, meera, id, [{ name: 'more.png', buffer: PNG }])).status()).toBe(403);
  });

  test('a resolved request takes no new files', async ({ request }) => {
    const s = await raiseAssigned(request, '10.100.59');
    await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' });
    await changeStatus(request, s.assignee, s.id, { toStatus: 'Resolved', comment: 'Done.' });

    expect((await uploadFiles(request, s.requester, s.id, [{ name: 'late.png', buffer: PNG }])).status()).toBe(409);
    expect((await uploadFiles(request, s.admin, s.id, [{ name: 'late.png', buffer: PNG }])).status()).toBe(409);
  });

  test('a file cannot be fetched through another request', async ({ request }) => {
    const first = await raiseAssigned(request, '10.100.60');
    const second = await raiseAssigned(request, '10.100.61');
    const [item] = (await (await uploadFiles(request, first.requester, first.id, [{ name: 'a.png', buffer: PNG }])).json()) as { id: number }[];

    expect((await request.get(`${apiUrl}/api/requests/${second.id}/attachments/${item.id}`, { headers: second.requester })).status()).toBe(404);
  });

  test('the rules endpoint tells the form the limits', async ({ request }) => {
    const ravi = bearer(await loginAs(request, users.requester, '10.100.62.1'));

    const response = await request.get(`${apiUrl}/api/attachments/rules`, { headers: ravi });
    expect(await response.json()).toEqual({ maxFileSizeBytes: 5242880, maxFilesPerRequest: 5, allowedExtensions: ['png', 'jpg', 'jpeg', 'pdf', 'txt', 'log'] });
  });
});
