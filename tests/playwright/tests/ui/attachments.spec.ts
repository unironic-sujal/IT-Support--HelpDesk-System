import { Locator, expect, test } from '@playwright/test';
import { EXE, LOG, PNG, uploadFiles } from '../support/files';
import { users } from '../support/env';
import { signInAs } from '../support/session';
import { changeStatus, raiseAssigned } from '../support/workflow';

test('a Requester attaches files on the request form, the page lists them, and a download gives the same file', async ({ page }) => {
  const title = `Docking station fails with files ${Date.now()}`;
  await signInAs(page, users.requester, '10.100.70.1');
  await page.goto('/requests/new?mode=form');

  await page.getByTestId('new-request-subcategory-select').selectOption({ label: 'Hardware' });
  await page.getByTestId('new-request-title-input').fill(title);
  await page.getByTestId('new-request-description-input').fill('The dock stopped working after the firmware update.');
  await page.getByTestId('new-request-asset-tag-input').fill('LT-0042');
  await page.getByTestId('new-request-device-type-select').selectOption({ label: 'Laptop' });

  await expect(page.getByTestId('attachment-picker-count-text')).toHaveText('0 / 5');
  await expect(page.getByTestId('attachment-picker-rules-text')).toContainText('Up to 5 files, 5 MB each');

  // A program renamed .png and a type that is not allowed are refused on the spot, with the reason.
  await page.getByTestId('attachment-picker-input').setInputFiles([
    { name: 'virus.png', mimeType: 'image/png', buffer: EXE },
    { name: 'tool.exe', mimeType: 'application/octet-stream', buffer: EXE },
    { name: 'display-settings.png', mimeType: 'image/png', buffer: PNG },
    { name: 'dock-diag.log', mimeType: 'text/plain', buffer: LOG },
  ]);
  await expect(page.getByTestId('attachment-picker-file')).toHaveCount(2);
  await expect(page.getByTestId('attachment-picker-error-text')).toHaveText([
    'virus.png: The contents do not match a .png file.',
    'tool.exe: Only PNG, JPG, JPEG, PDF, TXT, LOG files can be attached.',
  ]);
  await expect(page.getByTestId('attachment-picker-count-text')).toHaveText('2 / 5');

  // A file can be taken out again.
  await page.getByTestId('attachment-picker-remove-btn').first().click();
  await expect(page.getByTestId('attachment-picker-file')).toHaveCount(1);
  await page.getByTestId('attachment-picker-input').setInputFiles({ name: 'display-settings.png', mimeType: 'image/png', buffer: PNG });
  await expect(page.getByTestId('attachment-picker-file')).toHaveCount(2);

  await page.getByTestId('new-request-submit-btn').click();
  await expect(page).toHaveURL(/\/requests\/\d+$/);
  await expect(page.getByTestId('request-detail-title-text')).toHaveText(title);

  const card = page.getByTestId('attachments-card');
  await expect(card.getByTestId('attachments-count-text')).toHaveText('2');
  await expect(card.getByTestId('attachment-name-text')).toHaveText(['dock-diag.log', 'display-settings.png']);
  await expect(card.getByTestId('attachment-meta-text').first()).toContainText('Ravi Requester');

  const [download] = await Promise.all([page.waitForEvent('download'), card.getByTestId('attachment-download-btn').nth(1).click()]);
  expect(download.suggestedFilename()).toBe('display-settings.png');
  const path = await download.path();
  expect((await import('node:fs')).readFileSync(path).equals(PNG)).toBe(true);
});

test('the Assignee adds a file from the request page and the Requester sees it', async ({ page, browser, request }) => {
  const s = await raiseAssigned(request, '10.100.71');
  await signInAs(page, { email: `${s.assigneeName.split(' ')[0].toLowerCase()}.assignee@helpdesk.local`, password: users.assignee.password }, '10.100.71.8');
  await page.goto(`/requests/${s.id}`);

  const card = page.getByTestId('attachments-card');
  await expect(card.getByTestId('attachments-empty-text')).toBeVisible();
  await card.getByTestId('attachment-picker-input').setInputFiles({ name: 'fix-steps.txt', mimeType: 'text/plain', buffer: LOG });
  await card.getByTestId('attachments-upload-btn').click();

  await expect(card.getByTestId('attachment-name-text')).toHaveText('fix-steps.txt');
  await expect(card.getByTestId('attachment-meta-text')).toContainText(s.assigneeName);
  await expect(page.getByTestId('toast-text').first()).toContainText('The file was attached.');

  const context = await browser.newContext();
  const ravi = await context.newPage();
  await signInAs(ravi, users.requester, '10.100.71.9');
  await ravi.goto(`/requests/${s.id}`);
  await expect(ravi.getByTestId('attachment-name-text')).toHaveText('fix-steps.txt');
  await context.close();
});

test('after the request is resolved the files stay but nobody can add more', async ({ page, request }) => {
  const s = await raiseAssigned(request, '10.100.72');
  await signInAs(page, users.requester, '10.100.72.9');
  await page.goto(`/requests/${s.id}`);
  await expect(page.getByTestId('attachment-picker')).toBeVisible();

  // After resolution nobody can add files any more.
  const { changeStatus } = await import('../support/workflow');
  await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' });
  await changeStatus(request, s.assignee, s.id, { toStatus: 'Resolved', comment: 'Done.' });
  await page.reload();
  await expect(page.getByTestId('attachments-card')).toBeVisible();
  await expect(page.getByTestId('attachment-picker')).toHaveCount(0);
});

test('a Requester removes a file they added: Cancel keeps it, Remove deletes it, and the history shows the line without a reload', async ({ page, request }) => {
  const s = await raiseAssigned(request, '10.100.73');
  await uploadFiles(request, s.requester, s.id, [
    { name: 'password-on-screen.png', buffer: PNG, mimeType: 'image/png' },
    { name: 'keep-this.log', buffer: LOG, mimeType: 'text/plain' },
  ]);
  await signInAs(page, users.requester, '10.100.73.9');
  await page.goto(`/requests/${s.id}`);
  const card = page.getByTestId('attachments-card');
  await expect(card.getByTestId('attachment-name-text')).toHaveText(['password-on-screen.png', 'keep-this.log']);
  await expect(page.getByTestId('request-history-item').filter({ hasText: 'File added: password-on-screen.png' })).toHaveCount(1);

  // Asking is not removing.
  await card.getByTestId('attachment-remove-btn').first().click();
  await expect(page.getByTestId('attachment-remove-message-text')).toContainText('password-on-screen.png');
  // The dimmed layer covers the whole window, not just a box inside the page.
  const viewport = page.viewportSize()!;
  expect(await page.getByTestId('attachment-remove-backdrop').boundingBox()).toMatchObject({ x: 0, y: 0, width: viewport.width, height: viewport.height });
  await page.getByTestId('attachment-remove-cancel-btn').click();
  await expect(page.getByTestId('attachment-remove-dialog')).toHaveCount(0);
  await expect(card.getByTestId('attachment-item')).toHaveCount(2);

  await card.getByTestId('attachment-remove-btn').first().click();
  await page.getByTestId('attachment-remove-confirm-btn').click();

  await expect(page.getByTestId('toast-text').first()).toContainText('The file was removed.');
  await expect(card.getByTestId('attachment-name-text')).toHaveText(['keep-this.log']);
  await expect(card.getByTestId('attachments-count-text')).toHaveText('1');
  await expect(page.getByTestId('request-history-item').filter({ hasText: 'File removed: password-on-screen.png' })).toHaveCount(1);

  await page.reload();
  await expect(card.getByTestId('attachment-name-text')).toHaveText(['keep-this.log']);
  await expect(page.getByTestId('request-history-item').filter({ hasText: 'File removed: password-on-screen.png' })).toHaveCount(1);
});

test('only the person who added a file is offered Remove on it, an Admin on every file, and an Admin removing someone else\u2019s file is named in the history', async ({ page, browser, request }) => {
  const s = await raiseAssigned(request, '10.100.74');
  await uploadFiles(request, s.requester, s.id, [{ name: 'from-ravi.png', buffer: PNG, mimeType: 'image/png' }]);
  await uploadFiles(request, s.assignee, s.id, [{ name: 'from-assignee.log', buffer: LOG, mimeType: 'text/plain' }]);
  const row = (card: Locator, name: string) => card.getByTestId('attachment-item').filter({ hasText: name });

  await signInAs(page, { email: `${s.assigneeName.split(' ')[0].toLowerCase()}.assignee@helpdesk.local`, password: users.assignee.password }, '10.100.74.8');
  await page.goto(`/requests/${s.id}`);
  const assigneeCard = page.getByTestId('attachments-card');
  await expect(assigneeCard.getByTestId('attachment-item')).toHaveCount(2);
  await expect(row(assigneeCard, 'from-assignee.log').getByTestId('attachment-remove-btn')).toBeVisible();
  await expect(row(assigneeCard, 'from-ravi.png').getByTestId('attachment-remove-btn')).toHaveCount(0);

  const context = await browser.newContext();
  const asha = await context.newPage();
  await signInAs(asha, users.admin, '10.100.74.7');
  await asha.goto(`/requests/${s.id}`);
  const adminCard = asha.getByTestId('attachments-card');
  await expect(adminCard.getByTestId('attachment-remove-btn')).toHaveCount(2);
  await row(adminCard, 'from-ravi.png').getByTestId('attachment-remove-btn').click();
  await asha.getByTestId('attachment-remove-confirm-btn').click();

  await expect(adminCard.getByTestId('attachment-name-text')).toHaveText(['from-assignee.log']);
  const line = asha.getByTestId('request-history-item').filter({ hasText: 'File removed: from-ravi.png' });
  await expect(line).toContainText('Added by Ravi Requester');
  await expect(line).toContainText('Asha Admin');
  await context.close();
});

test('on a resolved request the person who added a file loses Remove, and an Admin can still remove it', async ({ page, browser, request }) => {
  const s = await raiseAssigned(request, '10.100.75');
  await uploadFiles(request, s.requester, s.id, [{ name: 'screen.png', buffer: PNG, mimeType: 'image/png' }]);
  await signInAs(page, users.requester, '10.100.75.9');
  await page.goto(`/requests/${s.id}`);
  await expect(page.getByTestId('attachment-remove-btn')).toHaveCount(1);

  await changeStatus(request, s.assignee, s.id, { toStatus: 'InProgress' });
  await changeStatus(request, s.assignee, s.id, { toStatus: 'Resolved', comment: 'Done.' });
  await page.reload();
  await expect(page.getByTestId('attachment-name-text')).toHaveText('screen.png');
  await expect(page.getByTestId('attachment-remove-btn')).toHaveCount(0);

  const context = await browser.newContext();
  const asha = await context.newPage();
  await signInAs(asha, users.admin, '10.100.75.7');
  await asha.goto(`/requests/${s.id}`);
  await asha.getByTestId('attachment-remove-btn').click();
  await asha.getByTestId('attachment-remove-confirm-btn').click();
  await expect(asha.getByTestId('attachments-empty-text')).toBeVisible();
  await context.close();
});
