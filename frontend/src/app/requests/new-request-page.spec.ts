import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { Observable, Subject, of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { AiFeatures, IntakeAnswer, IntakeDraft } from '../core/api/ai.models';
import { AiService } from '../core/api/ai.service';
import { CatalogService } from '../core/api/catalog.service';
import { ReasonCheck, SubCategory } from '../core/api/requests.models';
import { RequestsService } from '../core/api/requests.service';
import { NewRequestPage } from './new-request-page';

const subCategory = (over: Partial<SubCategory>): SubCategory => ({
  id: 1,
  name: 'Hardware',
  description: 'Laptops and screens.',
  defaultPriority: 'Medium',
  minimumPriority: 'Low',
  slaTargetMinutes: 1440,
  requiresApproval: false,
  assetTagRule: 'Optional',
  deviceTypeRule: 'Optional',
  requiresTargetSystem: false,
  requiresVpnDetails: false,
  ...over,
});

const vpn = subCategory({ id: 7, name: 'VPN Access', requiresApproval: true, requiresVpnDetails: true, assetTagRule: 'Hidden', deviceTypeRule: 'Hidden' });

const clear: ReasonCheck = { available: true, isClear: true, tip: 'The reason looks clear.', label: 'AI suggestion' };
const unclear: ReasonCheck = { available: true, isClear: false, tip: 'Add more detail: say what you need the access for and why.', label: 'AI suggestion' };

async function render(checkReason: (reason: string, id: number) => Observable<ReasonCheck>) {
  const check = vi.fn(checkReason);
  const create = vi.fn(() => of({ id: 99 }));
  await TestBed.configureTestingModule({
    imports: [NewRequestPage],
    providers: [
      provideRouter([{ path: 'requests/:id', component: NewRequestPage }]),
      { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap({ subCategoryId: '7' }) } } },
      {
        provide: CatalogService,
        useValue: {
          getCategory: () => of({ name: 'IT Support', description: 'Help with technology.' }),
          getSubCategories: () => of([subCategory({}), vpn]),
        },
      },
      { provide: RequestsService, useValue: { create } },
      { provide: AiService, useValue: { checkReason: check, features: () => of({ intake: false, assigneeSuggestion: false, workbench: false, digest: false, assistant: false, requesterAssistant: false, adminAssistant: false }) } },
    ],
  }).compileComponents();

  const fixture = TestBed.createComponent(NewRequestPage);
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;

  const byId = (id: string) => element.querySelector<HTMLElement>(`[data-testid="${id}"]`);
  const type = async (value: string) => {
    const input = byId('new-request-vpn-reason-input') as HTMLTextAreaElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    await fixture.whenStable();
  };
  const press = async () => {
    (byId('new-request-reason-check-btn') as HTMLButtonElement).click();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };

  return { fixture, byId, type, press, check, create };
}

describe('NewRequestPage reason check', () => {
  it('offers the check only on the VPN form, and only once there is a reason to check', async () => {
    const { byId, type, check } = await render(() => of(clear));

    const button = byId('new-request-reason-check-btn') as HTMLButtonElement;
    expect(button.disabled).toBe(true);

    await type('   ');
    expect(button.disabled).toBe(true);

    await type('Client migration on site.');
    expect(button.disabled).toBe(false);
    expect(check).not.toHaveBeenCalled();
  });

  it('shows a clear reason with the tip and the AI suggestion label', async () => {
    const { byId, type, press, check } = await render(() => of(clear));

    await type('Client migration on site.');
    await press();

    expect(check).toHaveBeenCalledWith('Client migration on site.', 7);
    expect(byId('new-request-reason-check-verdict-text')?.textContent).toContain('Your reason looks clear');
    expect(byId('new-request-reason-check-label-text')?.textContent?.trim()).toBe('AI suggestion');
    expect(byId('new-request-reason-check-tip-text')?.textContent?.trim()).toBe('The reason looks clear.');
    expect(byId('new-request-reason-check-submit-text')).toBeNull();
  });

  it('asks for a better reason when it needs improvement, and says the request can still be submitted', async () => {
    const { byId, type, press } = await render(() => of(unclear));

    await type('need vpn');
    await press();

    expect(byId('new-request-reason-check-verdict-text')?.textContent).toContain('could be clearer');
    expect(byId('new-request-reason-check-tip-text')?.textContent).toContain('Add more detail');
    expect(byId('new-request-reason-check-submit-text')?.textContent).toContain('You can still submit');
  });

  it('shows nothing when the AI could not answer', async () => {
    const { byId, type, press } = await render(() => of({ available: false, isClear: null, tip: null, label: 'AI suggestion' }));

    await type('Client migration on site.');
    await press();

    expect(byId('new-request-reason-check-result')).toBeNull();
    expect(byId('new-request-reason-check-note-text')).toBeNull();
  });

  it('shows nothing when the call fails, and the button works again', async () => {
    const { byId, type, press } = await render(() => throwError(() => new HttpErrorResponse({ status: 503 })));

    await type('Client migration on site.');
    await press();

    expect(byId('new-request-reason-check-result')).toBeNull();
    expect((byId('new-request-reason-check-btn') as HTMLButtonElement).disabled).toBe(false);
  });

  it('says to wait a minute when too many checks were asked for', async () => {
    const { byId, type, press } = await render(() =>
      throwError(() => new HttpErrorResponse({ status: 429, error: { status: 429, title: 'Too many requests' } })),
    );

    await type('Client migration on site.');
    await press();

    expect(byId('new-request-reason-check-result')).toBeNull();
    expect(byId('new-request-reason-check-note-text')?.textContent).toContain('Try again in a minute');
  });

  it('clears the advice as soon as the reason is edited, and drops an answer that arrives late', async () => {
    const pending = new Subject<ReasonCheck>();
    const { byId, type, press } = await render(() => pending);

    await type('Client migration on site.');
    await press();
    expect((byId('new-request-reason-check-btn') as HTMLButtonElement).textContent).toContain('Checking');

    await type('Client migration on site, three months.');
    pending.next(clear);

    expect(byId('new-request-reason-check-result')).toBeNull();
    expect((byId('new-request-reason-check-btn') as HTMLButtonElement).textContent).toContain('Check my reason');
  });

  it('never stops the request from being submitted', async () => {
    const { fixture, byId, type, press, create } = await render(() => of(unclear));
    await type('need vpn now please');
    await press();

    const set = (id: string, value: string) => {
      const control = byId(id) as HTMLInputElement;
      control.value = value;
      control.dispatchEvent(new Event('input'));
    };
    set('new-request-title-input', 'VPN access for a client project');
    set('new-request-description-input', 'I need to work from the client site.');
    set('new-request-vpn-start-input', new Date(Date.now() + 86_400_000).toISOString().slice(0, 10));
    fixture.detectChanges();
    (byId('new-request-submit-btn') as HTMLButtonElement).click();
    fixture.detectChanges();
    await fixture.whenStable();

    expect(create).toHaveBeenCalledTimes(1);
  });
});

const emptyDraft: IntakeDraft = {
  subCategoryId: null,
  subCategoryName: null,
  title: null,
  description: null,
  assetTag: null,
  deviceType: null,
  targetSystem: null,
  vpnStartDate: null,
  vpnDurationMonths: null,
  vpnReason: null,
};

const hardwareAnswer: IntakeAnswer = {
  reply: 'Here is what I have. Review it in the form.',
  ready: true,
  missing: [],
  draft: { ...emptyDraft, subCategoryId: 1, subCategoryName: 'Hardware', title: 'Laptop will not boot', description: 'It shows a black screen after the update.', assetTag: 'LT-4521', deviceType: 'Laptop' },
  source: 'basic',
  label: 'Basic assistant',
  interactionId: 41,
};

const vpnAnswer: IntakeAnswer = {
  ...hardwareAnswer,
  draft: {
    ...emptyDraft,
    subCategoryId: 7,
    subCategoryName: 'VPN Access',
    title: 'VPN access for Berlin',
    description: 'I need VPN while I work from Berlin.',
    vpnStartDate: '2999-01-05',
    vpnDurationMonths: 2,
    vpnReason: 'Working from the Berlin office for two months.',
  },
  interactionId: 52,
};

async function renderWithAssistant(options: { query?: Record<string, string>; features?: Observable<AiFeatures>; intake?: () => Observable<IntakeAnswer> } = {}) {
  const create = vi.fn(() => of({ id: 99 }));
  const intake = vi.fn(options.intake ?? (() => of(hardwareAnswer)));
  await TestBed.configureTestingModule({
    imports: [NewRequestPage],
    providers: [
      provideRouter([{ path: 'requests/:id', component: NewRequestPage }]),
      { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(options.query ?? {}) } } },
      {
        provide: CatalogService,
        useValue: {
          getCategory: () => of({ name: 'IT Support', description: 'Help with technology.' }),
          getSubCategories: () => of([subCategory({}), vpn]),
        },
      },
      { provide: RequestsService, useValue: { create } },
      {
        provide: AiService,
        useValue: { checkReason: vi.fn(), features: () => options.features ?? of({ intake: true, assigneeSuggestion: true, workbench: true, digest: true, assistant: false, requesterAssistant: false, adminAssistant: false }), intake },
      },
    ],
  }).compileComponents();

  const fixture = TestBed.createComponent(NewRequestPage);
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  const byId = (id: string) => element.querySelector<HTMLElement>(`[data-testid="${id}"]`);
  const settle = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  const chatShown = () => !byId('intake-chat')!.closest('app-intake-chat')!.hasAttribute('hidden');
  const formShown = () => !byId('new-request-form')!.parentElement!.hasAttribute('hidden');
  const chatAndOpenForm = async () => {
    const input = byId('intake-composer-input') as HTMLTextAreaElement;
    input.value = 'My laptop will not boot';
    input.dispatchEvent(new Event('input'));
    await settle();
    (byId('intake-send-btn') as HTMLButtonElement).click();
    await settle();
    (byId('intake-use-draft-btn') as HTMLButtonElement).click();
    await settle();
  };
  const value = (id: string) => (byId(id) as HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement).value;
  return { fixture, byId, settle, chatShown, formShown, chatAndOpenForm, value, create, intake };
}

describe('NewRequestPage with the assistant', () => {
  it('opens on the chat when the assistant is on, and keeps the form one click away', async () => {
    const { byId, chatShown, formShown, settle } = await renderWithAssistant();

    expect(byId('new-request-mode')).not.toBeNull();
    expect(chatShown()).toBe(true);
    expect(formShown()).toBe(false);
    expect(byId('new-request-mode-chat-btn')?.getAttribute('aria-pressed')).toBe('true');

    (byId('new-request-mode-form-btn') as HTMLButtonElement).click();
    await settle();
    expect(chatShown()).toBe(false);
    expect(formShown()).toBe(true);
    expect(byId('new-request-mode-form-btn')?.getAttribute('aria-pressed')).toBe('true');
  });

  it('opens on the form when the address asks for it or a sub-category is already chosen', async () => {
    const asked = await renderWithAssistant({ query: { mode: 'form' } });
    expect(asked.formShown()).toBe(true);
    expect(asked.chatShown()).toBe(false);
    expect(asked.byId('new-request-mode')).not.toBeNull();
    TestBed.resetTestingModule();

    const launched = await renderWithAssistant({ query: { subCategoryId: '7' } });
    expect(launched.formShown()).toBe(true);
    expect(launched.chatShown()).toBe(false);
    expect(launched.value('new-request-subcategory-select')).toContain('7');
  });

  it('shows only the form, with no switch, when the assistant is off or cannot be reached', async () => {
    const off = await renderWithAssistant({ features: of({ intake: false, assigneeSuggestion: false, workbench: false, digest: false, assistant: false, requesterAssistant: false, adminAssistant: false }) });
    expect(off.formShown()).toBe(true);
    expect(off.byId('new-request-mode')).toBeNull();
    expect(off.byId('intake-chat')).toBeNull();
    TestBed.resetTestingModule();

    const broken = await renderWithAssistant({ features: throwError(() => new HttpErrorResponse({ status: 500 })) });
    expect(broken.formShown()).toBe(true);
    expect(broken.byId('new-request-mode')).toBeNull();
  });

  it('shows nothing until it knows whether the assistant is on', async () => {
    const pending = new Subject<AiFeatures>();
    const { formShown, byId, settle } = await renderWithAssistant({ features: pending });

    expect(formShown()).toBe(false);
    expect(byId('new-request-mode')).toBeNull();

    pending.next({ intake: true, assigneeSuggestion: true, workbench: true, digest: true, assistant: false, requesterAssistant: false, adminAssistant: false });
    await settle();
    expect(byId('new-request-mode')).not.toBeNull();
  });

  it('keeps the chat when the Requester looks at the form and comes back', async () => {
    const { byId, settle, chatAndOpenForm } = await renderWithAssistant();

    await chatAndOpenForm();
    (byId('new-request-mode-chat-btn') as HTMLButtonElement).click();
    await settle();

    expect(byId('intake-chat-log')?.textContent).toContain('My laptop will not boot');
    expect(byId('intake-draft-card')).not.toBeNull();
  });

  it('puts the draft in the form, says where it came from, and shows what is wrong', async () => {
    const { byId, formShown, value, chatAndOpenForm } = await renderWithAssistant();

    await chatAndOpenForm();

    expect(formShown()).toBe(true);
    expect(byId('new-request-draft-note-text')?.textContent).toContain('The assistant filled this in');
    expect(value('new-request-subcategory-select')).toContain('1');
    expect(value('new-request-title-input')).toBe('Laptop will not boot');
    expect(value('new-request-description-input')).toBe('It shows a black screen after the update.');
    expect(value('new-request-asset-tag-input')).toBe('LT-4521');
    expect(value('new-request-device-type-select')).toContain('Laptop');
    expect(byId('new-request-rules-title-text')?.textContent?.trim()).toBe('Hardware');
  });

  it('fills the VPN fields, which only exist once the sub-category is chosen', async () => {
    const { value, chatAndOpenForm, byId } = await renderWithAssistant({ intake: () => of(vpnAnswer) });

    await chatAndOpenForm();

    expect(byId('new-request-vpn-fields')).not.toBeNull();
    expect(value('new-request-vpn-start-input')).toBe('2999-01-05');
    expect(value('new-request-vpn-duration-select')).toContain('2');
    expect(value('new-request-vpn-reason-input')).toBe('Working from the Berlin office for two months.');
    expect(byId('new-request-asset-tag-input')).toBeNull();
  });

  it('submits the usual request and names the chat that drafted it', async () => {
    const { byId, create, chatAndOpenForm, settle } = await renderWithAssistant();

    await chatAndOpenForm();
    (byId('new-request-submit-btn') as HTMLButtonElement).click();
    await settle();

    expect(create).toHaveBeenCalledTimes(1);
    expect(create).toHaveBeenCalledWith(
      expect.objectContaining({ subCategoryId: 1, title: 'Laptop will not boot', assetTag: 'LT-4521', deviceType: 'Laptop', assistantInteractionId: 41 }),
    );
  });

  it('sends no chat id when the form was filled in by hand', async () => {
    const { fixture, byId, create, settle } = await renderWithAssistant({ query: { mode: 'form', subCategoryId: '1' } });
    const set = (id: string, text: string) => {
      const control = byId(id) as HTMLInputElement;
      control.value = text;
      control.dispatchEvent(new Event('input'));
    };
    set('new-request-title-input', 'Monitor flickers');
    set('new-request-description-input', 'The second monitor flickers.');
    fixture.detectChanges();
    (byId('new-request-submit-btn') as HTMLButtonElement).click();
    await settle();

    expect(create).toHaveBeenCalledTimes(1);
    expect((create.mock.calls[0] as unknown[])[0]).not.toHaveProperty('assistantInteractionId');
  });

  it('drops the chat and shows the form when the server says the assistant is off', async () => {
    const { byId, formShown, settle } = await renderWithAssistant({ intake: () => throwError(() => new HttpErrorResponse({ status: 404, error: { status: 404, title: 'Not Found' } })) });

    const input = byId('intake-composer-input') as HTMLTextAreaElement;
    input.value = 'hello';
    input.dispatchEvent(new Event('input'));
    await settle();
    (byId('intake-send-btn') as HTMLButtonElement).click();
    await settle();

    expect(formShown()).toBe(true);
    expect(byId('new-request-mode')).toBeNull();
    expect(byId('intake-chat')).toBeNull();
  });
});
