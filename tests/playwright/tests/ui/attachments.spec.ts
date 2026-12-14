import { expect, test } from '@playwright/test';
import { EXE, LOG, PNG } from '../support/files';
import { users } from '../support/env';
import { signInAs } from '../support/session';
import { raiseAssigned } from '../support/workflow';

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
