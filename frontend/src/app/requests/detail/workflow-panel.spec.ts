import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { RequestDetail } from '../../core/api/requests.models';
import { RequestsService } from '../../core/api/requests.service';
import { WorkflowPanel, WorkflowPanelKind } from './workflow-panel';

const request = { id: 12, rowVersion: 'AAAAAAAAB9E=' } as RequestDetail;

async function setup(kind: WorkflowPanelKind) {
  const changeStatus = vi.fn<RequestsService['changeStatus']>(() =>
    of({ id: 12 } as RequestDetail),
  );
  TestBed.configureTestingModule({
    providers: [{ provide: RequestsService, useValue: { changeStatus } }],
  });
  const fixture: ComponentFixture<WorkflowPanel> = TestBed.createComponent(WorkflowPanel);
  fixture.componentRef.setInput('kind', kind);
  fixture.componentRef.setInput('request', request);
  const element = fixture.nativeElement as HTMLElement;
  const byId = (id: string) => element.querySelector<HTMLElement>(`[data-testid="${id}"]`);
  const settle = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  await settle();

  const label = () =>
    byId('workflow-message-input')!
      .closest('label')!
      .querySelector('.field-label')!
      .textContent!.replace(/\s+/g, ' ')
      .trim();
  const pick = async (reason: string) => {
    const select = byId('workflow-hold-reason-select') as HTMLSelectElement;
    select.value = reason;
    select.dispatchEvent(new Event('change'));
    await settle();
  };
  const write = async (text: string) => {
    const box = byId('workflow-message-input') as HTMLTextAreaElement;
    box.value = text;
    box.dispatchEvent(new Event('input'));
    await settle();
  };
  const confirm = async () => {
    byId('workflow-confirm-btn')!.click();
    await settle();
  };
  return { byId, label, pick, write, confirm, changeStatus };
}

describe('WorkflowPanel asking for a hold', () => {
  it('asks for a message to the requester, which is required, when the hold waits for information', async () => {
    const { byId, label } = await setup('hold');

    expect(label()).toBe('Message to the requester (Required)');
    expect(byId('workflow-message-input')!.getAttribute('placeholder')).toBe(
      'What do you need from the requester?',
    );
    expect(byId('workflow-message-hint-text')).toBeNull();
  });

  it('asks why approval is needed, and says who reads it, when the hold waits for an Admin', async () => {
    const { byId, label, pick } = await setup('hold');

    await pick('Approval');

    expect(label()).toBe('Why does this need approval? (Optional)');
    expect(byId('workflow-message-input')!.getAttribute('placeholder')).toContain(
      'what needs approving',
    );
    expect(byId('workflow-message-hint-text')!.textContent).toContain(
      'The Admin who decides reads this with the approval',
    );
    expect(byId('workflow-message-hint-text')!.textContent).toContain(
      'The requester reads it in the conversation too',
    );
  });

  it('asks for an update when the hold waits for a third party, and changes back when the reason does', async () => {
    const { byId, label, pick } = await setup('hold');

    await pick('ThirdParty');
    expect(label()).toBe('Update for the requester (Optional)');
    expect(byId('workflow-message-hint-text')!.textContent).toContain(
      'The requester reads this in the conversation',
    );

    await pick('Information');
    expect(label()).toBe('Message to the requester (Required)');
    expect(byId('workflow-message-hint-text')).toBeNull();
  });

  it('sends the words with the hold reason, and sends none when nothing was written', async () => {
    const { pick, write, confirm, changeStatus } = await setup('hold');
    await pick('Approval');

    await confirm();
    expect(changeStatus).toHaveBeenLastCalledWith(12, {
      toStatus: 'BlockedWaitingForApproval',
      holdReason: 'Approval',
      comment: undefined,
      rowVersion: 'AAAAAAAAB9E=',
    });

    await write('  Needs a licence for the CAD tool.  ');
    await confirm();
    expect(changeStatus).toHaveBeenLastCalledWith(12, {
      toStatus: 'BlockedWaitingForApproval',
      holdReason: 'Approval',
      comment: 'Needs a licence for the CAD tool.',
      rowVersion: 'AAAAAAAAB9E=',
    });
  });

  it('keeps the other panels asking what they always asked', async () => {
    expect((await setup('resolve')).label()).toBe('Resolution comment (Required)');
    TestBed.resetTestingModule();
    expect((await setup('reject')).label()).toBe('Why is it rejected? (Required)');
  });
});
