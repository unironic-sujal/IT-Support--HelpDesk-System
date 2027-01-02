import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { ManagementCounts } from '../../core/api/management-counts';
import { PagedResult } from '../../core/api/requests.models';
import {
  DEFAULT_SIGN_IN_FILTERS,
  SIGN_IN_RESULTS,
  SignInEvent,
  SignInFilters,
} from '../../core/api/sign-ins.models';
import { SignInsService } from '../../core/api/sign-ins.service';
import { Notifier } from '../../core/ui/notifier';
import { SignInsPage } from './sign-ins-page';
import {
  sameSignInFilters,
  signInFiltersFromParams,
  signInParamsFromFilters,
} from './sign-ins-query-params';

const event = (over: Partial<SignInEvent>): SignInEvent => ({
  id: 1,
  outcome: 'SignedIn',
  userName: 'Ravi Requester',
  email: 'ravi@helpdesk.local',
  ipAddress: '203.0.113.7',
  device: 'Chrome on Windows',
  createdAt: '2026-12-01T09:30:00Z',
  ...over,
});

const lines: SignInEvent[] = [
  event({
    id: 3,
    outcome: 'UnknownAccount',
    userName: null,
    email: 'stranger@example.com',
    ipAddress: null,
    device: 'Not a browser',
  }),
  event({ id: 2, outcome: 'AccountLocked' }),
  event({ id: 1 }),
];

const page = (items: SignInEvent[]): PagedResult<SignInEvent> => ({
  items,
  page: 1,
  pageSize: 25,
  totalCount: items.length,
});

function setup(
  overrides: Partial<Record<keyof SignInsService, unknown>> = {},
  items: SignInEvent[] = lines,
) {
  const base = {
    list: vi.fn<(filters: SignInFilters) => unknown>(() => of(page(items))),
    exportCsv: vi.fn(() => of({ rows: 3, truncated: false })),
  };
  const service = { ...base, ...overrides } as typeof base;
  const notifier = { success: vi.fn(), error: vi.fn() };
  const counts = {
    userCount: signal<number | null>(8),
    subCategoryCount: signal<number | null>(9),
    ensureLoaded: vi.fn(),
  };

  TestBed.configureTestingModule({
    imports: [SignInsPage],
    providers: [
      provideRouter([]),
      { provide: SignInsService, useValue: service },
      { provide: Notifier, useValue: notifier },
      { provide: ManagementCounts, useValue: counts },
    ],
  });

  const fixture = TestBed.createComponent(SignInsPage);
  fixture.detectChanges();
  return { fixture, element: fixture.nativeElement as HTMLElement, service, notifier };
}

const find = (root: ParentNode, id: string) =>
  root.querySelector<HTMLElement>(`[data-testid="${id}"]`);
const texts = (root: ParentNode, id: string) =>
  Array.from(root.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`)).map((item) =>
    item.textContent?.trim(),
  );

async function settle(fixture: { detectChanges(): void; whenStable(): Promise<unknown> }) {
  await fixture.whenStable();
  fixture.detectChanges();
}

function type(root: ParentNode, id: string, value: string, name = 'change') {
  const input = find(root, id) as HTMLInputElement | HTMLSelectElement;
  input.value = value;
  input.dispatchEvent(new Event(name));
}

describe('SignInsPage', () => {
  it('lists each attempt with who, how it ended, where from and on what', async () => {
    const { fixture, element } = setup();
    await settle(fixture);

    expect(texts(element, 'signins-name-text')).toEqual([
      'No account',
      'Ravi Requester',
      'Ravi Requester',
    ]);
    expect(texts(element, 'signins-email-text')).toEqual([
      'stranger@example.com',
      'ravi@helpdesk.local',
      'ravi@helpdesk.local',
    ]);
    expect(texts(element, 'signins-result-text')).toEqual([
      'No such account',
      'Wrong password, now locked',
      'Signed in',
    ]);
    expect(texts(element, 'signins-ip-text')).toEqual(['Unknown', '203.0.113.7', '203.0.113.7']);
    expect(texts(element, 'signins-device-text')).toEqual([
      'Not a browser',
      'Chrome on Windows',
      'Chrome on Windows',
    ]);
    expect(find(element, 'system-tab-signins-link')?.getAttribute('href')).toBe('/admin/sign-ins');
  });

  it('asks the server for the chosen result and dates, keeps them in the URL and clears them again', async () => {
    const { fixture, element, service } = setup();
    await settle(fixture);
    const calls = service.list.mock.calls.length;

    type(element, 'signins-result-select', 'Failed');
    await settle(fixture);
    expect(service.list).toHaveBeenCalledTimes(calls + 1);
    expect(TestBed.inject(Router).url).toBe('/?result=Failed');

    type(element, 'signins-from-input', '2026-12-05');
    type(element, 'signins-to-input', '2026-12-01');
    fixture.detectChanges();
    expect(service.list).toHaveBeenLastCalledWith(
      expect.objectContaining({ result: 'Failed', from: '2026-12-05', to: '2026-12-01', page: 1 }),
    );
    expect(find(element, 'signins-range-error-text')).not.toBeNull();

    find(element, 'signins-clear-btn')!.click();
    fixture.detectChanges();
    expect(service.list).toHaveBeenLastCalledWith(DEFAULT_SIGN_IN_FILTERS);
    expect(find(element, 'signins-clear-btn')).toBeNull();
  });

  it('waits for a pause in typing, and drops the text when the filters are cleared first', async () => {
    vi.useFakeTimers();
    try {
      const { fixture, element, service } = setup();
      const calls = service.list.mock.calls.length;

      type(element, 'signins-search-input', 'Ra', 'input');
      await vi.advanceTimersByTimeAsync(100);
      type(element, 'signins-search-input', 'Ravi', 'input');
      await vi.advanceTimersByTimeAsync(300);
      fixture.detectChanges();
      expect(service.list).toHaveBeenCalledTimes(calls + 1);
      expect(service.list).toHaveBeenLastCalledWith(expect.objectContaining({ search: 'Ravi' }));

      type(element, 'signins-search-input', 'Priya', 'input');
      find(element, 'signins-clear-btn')!.click();
      await vi.advanceTimersByTimeAsync(1000);
      expect(service.list).toHaveBeenLastCalledWith(expect.objectContaining({ search: '' }));
    } finally {
      vi.useRealTimers();
    }
  });

  it('opens already narrowed when the URL has a result', async () => {
    const params = convertToParamMap({ result: 'Failed' });
    TestBed.overrideProvider(ActivatedRoute, {
      useValue: { snapshot: { queryParamMap: params }, queryParamMap: of(params) },
    });
    const { fixture, service } = setup();
    await settle(fixture);

    expect(service.list).toHaveBeenCalledTimes(1);
    expect(service.list).toHaveBeenCalledWith(expect.objectContaining({ result: 'Failed' }));
  });

  it('saves a CSV of the current filters, says how many lines it holds and shows why it failed', async () => {
    const failure = new HttpErrorResponse({
      status: 500,
      error: { status: 500, detail: 'Try again in a moment.' },
    });
    const exportCsv = vi
      .fn()
      .mockReturnValueOnce(of({ rows: 1, truncated: false }))
      .mockReturnValueOnce(throwError(() => failure));
    const { fixture, element, notifier } = setup({ exportCsv });
    await settle(fixture);
    type(element, 'signins-result-select', 'WrongPassword');
    fixture.detectChanges();

    find(element, 'signins-export-btn')!.click();
    await settle(fixture);
    expect(exportCsv).toHaveBeenCalledWith(expect.objectContaining({ result: 'WrongPassword' }));
    expect(notifier.success).toHaveBeenCalledWith('Saved 1 line.');

    find(element, 'signins-export-btn')!.click();
    await settle(fixture);
    expect(notifier.error).toHaveBeenCalledWith('Try again in a moment.');
  });

  it('has nothing to export when nothing matches, and offers to clear the filters', async () => {
    const { fixture, element } = setup({}, []);
    await settle(fixture);

    expect((find(element, 'signins-export-btn') as HTMLButtonElement).disabled).toBe(true);
    expect(find(element, 'signins-empty-clear-btn')).toBeNull();

    type(element, 'signins-result-select', 'Failed');
    fixture.detectChanges();
    expect(find(element, 'signins-empty-clear-btn')).not.toBeNull();
  });

  it('shows the API reason and retries when the history cannot be loaded', async () => {
    const failure = new HttpErrorResponse({
      status: 500,
      error: { status: 500, detail: 'The database is busy.' },
    });
    const list = vi
      .fn()
      .mockReturnValueOnce(throwError(() => failure))
      .mockReturnValue(of(page(lines)));
    const { fixture, element } = setup({ list });
    await settle(fixture);
    expect(find(element, 'signins-error')?.textContent).toContain('The database is busy.');

    find(element, 'signins-error')!.querySelector('button')!.click();
    await settle(fixture);
    expect(texts(element, 'signins-name-text')).toHaveLength(3);
  });
});

describe('the filters of the sign-in history in the URL', () => {
  it('reads what it knows and ignores the rest', () => {
    const read = (values: Record<string, string>) =>
      signInFiltersFromParams(convertToParamMap(values), {
        ...DEFAULT_SIGN_IN_FILTERS,
        page: 4,
        pageSize: 50,
      });

    expect(
      read({ result: 'Failed', from: '2026-12-01', to: '2026-12-02', search: 'ravi' }),
    ).toEqual({
      page: 1,
      pageSize: 50,
      result: 'Failed',
      from: '2026-12-01',
      to: '2026-12-02',
      search: 'ravi',
    });
    expect(read({ result: 'Hacked', from: 'yesterday', to: '1', search: 'x'.repeat(200) })).toEqual(
      {
        page: 1,
        pageSize: 50,
        result: '',
        from: '',
        to: '',
        search: 'x'.repeat(100),
      },
    );
  });

  it('writes only what narrows the history and compares without the page', () => {
    const failed = { ...DEFAULT_SIGN_IN_FILTERS, result: 'Failed' };
    expect(signInParamsFromFilters(failed)).toEqual({
      result: 'Failed',
      from: null,
      to: null,
      search: null,
    });
    expect(sameSignInFilters(failed, { ...failed, page: 3 })).toBe(true);
    expect(sameSignInFilters(failed, DEFAULT_SIGN_IN_FILTERS)).toBe(false);
  });

  it('offers every outcome once, and all failures together', () => {
    expect(SIGN_IN_RESULTS.map(({ code }) => code)).toEqual([
      'SignedIn',
      'Failed',
      'WrongPassword',
      'AccountLocked',
      'RefusedWhileLocked',
      'UnknownAccount',
      'InactiveAccount',
    ]);
  });
});
