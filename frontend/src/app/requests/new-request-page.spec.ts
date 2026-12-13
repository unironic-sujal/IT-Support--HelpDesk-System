import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { Observable, Subject, of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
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
      { provide: AiService, useValue: { checkReason: check } },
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
