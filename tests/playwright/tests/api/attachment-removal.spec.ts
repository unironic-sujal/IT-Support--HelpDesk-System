import { APIRequestContext, expect, test } from '@playwright/test';
import { bearer, loginAs } from '../support/api';
import { PNG, listFiles, uploadFiles } from '../support/files';
import { apiUrl, users } from '../support/env';
import { changeStatus, raiseAssigned } from '../support/workflow';

type Headers = Record<string, string>;

/** Adds one file and returns its id. */
async function addFile(request: APIRequestContext, headers: Headers, requestId: number, name: string): Promise<number> {
  const response = await uploadFiles(request, headers, requestId, [{ name, buffer: PNG, mimeType: 'image/png' }]);
  expect(response.status()).toBe(201);
  const list = (await response.json()) as { id: number; fileName: string }[];
  return list.find((item) => item.fileName === name)!.id;
}

const removeFile = (request: APIRequestContext, headers: Headers, requestId: number, attachmentId: number) =>
  request.delete(`${apiUrl}/api/requests/${requestId}/attachments/${attachmentId}`, { headers });

const downloadFile = (request: APIRequestContext, headers: Headers, requestId: number, attachmentId: number) =>
  request.get(`${apiUrl}/api/requests/${requestId}/attachments/${attachmentId}`, { headers });

async function fileEvents(request: APIRequestContext, headers: Headers, requestId: number) {
  const response = await request.get(`${apiUrl}/api/requests/${requestId}/history`, { headers });
  expect(response.status()).toBe(200);
  const history = (await response.json()) as {
    eventType: string;
    oldValue: string | null;
    newValue: string | null;
    reason: string | null;
    actorName: string;
  }[];
  return history
    .filter((entry) => entry.eventType === 'AttachmentAdded' || entry.eventType === 'AttachmentRemoved')
    .map(({ eventType, oldValue, newValue, reason, actorName }) => ({ eventType, oldValue, newValue, reason, actorName }));
}

test.describe('removing files', () => {
  test('whoever added a file can remove it: it is gone from the list and cannot be downloaded, and the history keeps a line for each step', async ({
    request,
  }) => {
    const s = await raiseAssigned(request, '10.113.1');
    const shot = await addFile(request, s.requester, s.id, 'password-on-screen.png');
    await addFile(request, s.requester, s.id, 'keep-this.png');

    const removed = await removeFile(request, s.requester, s.id, shot);

    expect(removed.status()).toBe(204);
    expect((await listFiles(request, s.requester, s.id)).map((item) => item.fileName)).toEqual(['keep-this.png']);
    expect((await downloadFile(request, s.requester, s.id, shot)).status()).toBe(404);
    expect((await downloadFile(request, s.assignee, s.id, shot)).status()).toBe(404);
    expect(await fileEvents(request, s.requester, s.id)).toEqual([
      { eventType: 'AttachmentAdded', oldValue: null, newValue: 'password-on-screen.png', reason: null, actorName: 'Ravi Requester' },
      { eventType: 'AttachmentAdded', oldValue: null, newValue: 'keep-this.png', reason: null, actorName: 'Ravi Requester' },
      { eventType: 'AttachmentRemoved', oldValue: 'password-on-screen.png', newValue: null, reason: null, actorName: 'Ravi Requester' },
    ]);
  });

  test('removing a file frees its place in the five file limit, and removing it twice is a 404', async ({ request }) => {
    const s = await raiseAssigned(request, '10.113.2');
    const ids: number[] = [];
    for (const name of ['1.png', '2.png', '3.png', '4.png', '5.png']) {
      ids.push(await addFile(request, s.requester, s.id, name));
    }
    expect((await uploadFiles(request, s.requester, s.id, [{ name: '6.png', buffer: PNG }])).status()).toBe(400);

    expect((await removeFile(request, s.requester, s.id, ids[2])).status()).toBe(204);

    expect((await uploadFiles(request, s.requester, s.id, [{ name: '6.png', buffer: PNG }])).status()).toBe(201);
    expect((await removeFile(request, s.requester, s.id, ids[2])).status()).toBe(404);
  });

  test('an Admin can remove a file somebody else added, and the history says who added it', async ({ request }) => {
    const s = await raiseAssigned(request, '10.113.3');
    const shot = await addFile(request, s.requester, s.id, 'leaked-token.png');

    expect((await removeFile(request, s.admin, s.id, shot)).status()).toBe(204);

    expect(await listFiles(request, s.requester, s.id)).toEqual([]);
    const events = await fileEvents(request, s.requester, s.id);
    expect(events.at(-1)).toEqual({
      eventType: 'AttachmentRemoved',
      oldValue: 'leaked-token.png',
      newValue: null,
      reason: 'Added by Ravi Requester',
      actorName: 'Asha Admin',
    });
  });

  test('the Assignee can remove their own file but not the requester’s, and the requester cannot remove the Assignee’s', async ({
    request,
  }) => {
    const s = await raiseAssigned(request, '10.113.4');
    const fromRavi = await addFile(request, s.requester, s.id, 'from-ravi.png');
    const fromAssignee = await addFile(request, s.assignee, s.id, 'from-assignee.png');

    const wrongAssignee = await removeFile(request, s.assignee, s.id, fromRavi);
    expect(wrongAssignee.status()).toBe(403);
    expect(((await wrongAssignee.json()) as { detail: string }).detail).toBe(
      'Only the person who added a file, or an Admin, can remove it.',
    );
    expect((await removeFile(request, s.requester, s.id, fromAssignee)).status()).toBe(403);
    expect(await listFiles(request, s.admin, s.id)).toHaveLength(2);

    expect((await removeFile(request, s.assignee, s.id, fromAssignee)).status()).toBe(204);
    expect((await listFiles(request, s.admin, s.id)).map((item) => item.fileName)).toEqual(['from-ravi.png']);
  });

  test('the list tells each person which files they may remove', async ({ request }) => {
    const s = await raiseAssigned(request, '10.113.5');
    await addFile(request, s.requester, s.id, 'from-ravi.png');
    await addFile(request, s.assignee, s.id, 'from-assignee.png');
    const removable = async (headers: Headers) =>
      (await listFiles(request, headers, s.id)).filter((item) => (item as { canRemove?: boolean }).canRemove).map((item) => item.fileName);

    expect(await removable(s.requester)).toEqual(['from-ravi.png']);
    expect(await removable(s.assignee)).toEqual(['from-assignee.png']);
    expect(await removable(s.admin)).toEqual(['from-ravi.png', 'from-assignee.png']);
  });

  test('on a resolved request the uploader is told to reopen it or ask an Admin, and an Admin can still remove the file', async ({
    request,
  }) => {
    const s = await raiseAssigned(request, '10.113.6');
    const shot = await addFile(request, s.requester, s.id, 'screen.png');
    await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' });
    await changeStatus(request, s.assignee, s.id, { toStatus: 'Resolved', comment: 'Done.' });

    const refused = await removeFile(request, s.requester, s.id, shot);
    expect(refused.status()).toBe(409);
    expect(((await refused.json()) as { detail: string }).detail).toContain('Reopen it first, or ask an Admin');
    expect(await listFiles(request, s.requester, s.id)).toHaveLength(1);

    expect((await removeFile(request, s.admin, s.id, shot)).status()).toBe(204);
    expect(await listFiles(request, s.requester, s.id)).toEqual([]);
  });

  test('nobody outside the request can remove anything, a file cannot be removed through another request, and signing in is required', async ({
    request,
  }) => {
    const s = await raiseAssigned(request, '10.113.7');
    const other = await raiseAssigned(request, '10.113.8');
    const shot = await addFile(request, s.requester, s.id, 'screen.png');
    const priya = bearer(await loginAs(request, users.otherRequester, '10.113.7.9'));

    expect((await removeFile(request, priya, s.id, shot)).status()).toBe(404);
    expect((await removeFile(request, other.requester, other.id, shot)).status()).toBe(404);
    expect((await request.delete(`${apiUrl}/api/requests/${s.id}/attachments/${shot}`)).status()).toBe(401);
    expect(await listFiles(request, s.requester, s.id)).toHaveLength(1);
  });
});
