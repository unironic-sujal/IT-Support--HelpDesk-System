import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, Subject, of, throwError } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { Routing, RoutingChange } from '../core/api/routing.models';
import { RoutingService } from '../core/api/routing.service';
import { Notifier } from '../core/ui/notifier';
import { RoutingPage } from './routing-page';

const routing: Routing = {
  assignees: [
    {
      id: 4,
      fullName: 'Neha Assignee',
      email: 'neha@helpdesk.local',
      department: null,
      isActive: true,
      isAvailable: true,
      openRequests: 0,
      lastAssignedAt: null,
      subCategoryIds: [],
    },
    {
      id: 5,
      fullName: 'Omar Assignee',
      email: 'omar@helpdesk.local',
      department: null,
      isActive: false,
      isAvailable: true,
      openRequests: 1,
      lastAssignedAt: null,
      subCategoryIds: [2],
    },
    {
      id: 3,
      fullName: 'Sam Assignee',
      email: 'sam@helpdesk.local',
      department: null,
      isActive: true,
      isAvailable: true,
      openRequests: 5,
      lastAssignedAt: '2026-12-08T14:30:00Z',
      subCategoryIds: [1, 3, 4],
    },
  ],
  subCategories: [
    { id: 1, name: 'Hardware', requiresApproval: false },
    { id: 2, name: 'VPN Access', requiresApproval: true },
    { id: 3, name: 'Printers', requiresApproval: false },
    { id: 4, name: 'Email', requiresApproval: false },
  ],
};

/** Answers like the API: the whole screen with the changes in it. */
function answer(changes: RoutingChange[], base = routing): Routing {
  return {
    ...base,
    assignees: base.assignees.map((item) => ({
      ...item,
      ...changes.find((change) => change.id === item.id),
    })),
  };
}

type Save = (changes: RoutingChange[]) => Observable<Routing>;

async function render(data = routing, save = vi.fn<Save>((changes) => of(answer(changes, data)))) {
  await TestBed.configureTestingModule({
    imports: [RoutingPage],
    providers: [{ provide: RoutingService, useValue: { get: () => of(data), save } }],
  }).compileComponents();

  const fixture = TestBed.createComponent(RoutingPage);
  await settle(fixture);
  return {
    fixture,
    element: fixture.nativeElement as HTMLElement,
    save,
    notifier: TestBed.inject(Notifier),
  };
}

async function settle(fixture: ComponentFixture<unknown>): Promise<void> {
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
}

/** The menu opens in a layer above the page, so it is looked up in the whole document. */
const all = (id: string, root: ParentNode = document) =>
  Array.from(root.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`));
const texts = (id: string, root?: ParentNode) =>
  all(id, root).map((item) => item.textContent?.replace(/\s+/g, ' ').trim());
const button = (id: string) => all(id)[0] as HTMLButtonElement;

async function choose(fixture: ComponentFixture<unknown>, row: number, id: string): Promise<void> {
  all('routing-availability-btn')[row].click();
  await settle(fixture);
  button(id).click();
  await settle(fixture);
}

describe('RoutingPage', () => {
  afterEach(() => TestBed.resetTestingModule());

  it('lists every Assignee with availability, sub-categories and workload, and says who covers what', async () => {
    await render();

    expect(texts('routing-assignee-name-text')).toEqual([
      'Neha Assignee',
      'Omar Assignee',
      'Sam Assignee',
    ]);
    expect(texts('routing-open-count-text')).toEqual(['0', '1', '5']);
    expect(texts('routing-handles-cell')).toEqual([
      'Nothing yet',
      'VPN Access',
      'Hardware Printers +1 more: Email',
    ]);
    expect(texts('routing-coverage-text')).toEqual([
      '1 available',
      'Nobody',
      '1 available',
      '1 available',
    ]);
    expect(texts('routing-gap-text')).toEqual(['1 sub-category has nobody available']);
    // An inactive account has nothing to switch or edit.
    expect(all('routing-inactive-badge')).toHaveLength(1);
    expect(all('routing-availability-btn')).toHaveLength(2);
    expect(all('routing-edit-btn')).toHaveLength(2);
  });

  it('saves availability at once, for that person only, says what is left uncovered and can undo it', async () => {
    const { fixture, save, notifier } = await render();

    await choose(fixture, 1, 'routing-set-unavailable-btn');

    expect(save.mock.calls).toEqual([[[{ id: 3, isAvailable: false }]]]);
    expect(texts('routing-availability-btn')[1]).toContain('Unavailable');
    const toast = notifier.toasts()[0];
    expect(toast.message).toBe(
      'Sam Assignee is now unavailable. Nobody can take new requests for Hardware, Printers and Email.',
    );

    notifier.act(toast);
    await settle(fixture);

    expect(save).toHaveBeenLastCalledWith([{ id: 3, isAvailable: true }]);
    expect(texts('routing-availability-btn')[1]).not.toContain('Unavailable');
    expect(notifier.toasts().map((item) => [item.message, item.action])).toEqual([
      ['Sam Assignee is now available.', undefined],
    ]);
  });

  it('does nothing when the choice is the one already made', async () => {
    const { fixture, save } = await render();

    await choose(fixture, 0, 'routing-set-available-btn');

    expect(save).not.toHaveBeenCalled();
  });

  it('keeps the old availability and says why when it could not be saved', async () => {
    const failing = vi.fn<Save>(() =>
      throwError(
        () =>
          new HttpErrorResponse({
            status: 409,
            error: { status: 409, detail: 'The routing was changed by someone else.' },
          }),
      ),
    );
    const { fixture, notifier } = await render(routing, failing);

    await choose(fixture, 0, 'routing-set-unavailable-btn');

    expect(texts('routing-availability-btn')[0]).not.toContain('Unavailable');
    expect(notifier.toasts()[0]).toMatchObject({
      tone: 'error',
      message:
        'The availability of Neha Assignee was not changed. The routing was changed by someone else.',
    });
  });

  it('keeps both changes when two answers arrive in the wrong order', async () => {
    const answers: Subject<Routing>[] = [];
    const { fixture } = await render(
      routing,
      vi.fn<Save>(() => {
        const next = new Subject<Routing>();
        answers.push(next);
        return next;
      }),
    );

    await choose(fixture, 0, 'routing-set-unavailable-btn');
    await choose(fixture, 1, 'routing-set-unavailable-btn');
    answers[1].next(
      answer([
        { id: 4, isAvailable: false },
        { id: 3, isAvailable: false },
      ]),
    );
    answers[0].next(answer([{ id: 4, isAvailable: false }]));
    await settle(fixture);

    expect(texts('routing-availability-btn').every((text) => text?.includes('Unavailable'))).toBe(
      true,
    );
  });

  it('filters by sub-category, availability and words, and clears', async () => {
    const { fixture } = await render();

    all('routing-cover-btn')[1].click();
    await settle(fixture);
    expect(texts('routing-assignee-name-text')).toEqual(['Omar Assignee']);
    button('routing-sub-category-chip').click();
    button('routing-filter-available-btn').click();
    await settle(fixture);
    expect(texts('routing-assignee-name-text')).toEqual(['Neha Assignee', 'Sam Assignee']);

    const search = all('routing-search-input')[0] as HTMLInputElement;
    search.value = 'nobody like this';
    search.dispatchEvent(new Event('input'));
    await settle(fixture);
    expect(all('routing-no-match-card')).toHaveLength(1);
    button('routing-clear-btn').click();
    await settle(fixture);
    expect(texts('routing-assignee-name-text')).toHaveLength(3);
  });

  it('shows ten people at a time and goes back to a page that exists when the list gets shorter', async () => {
    const many: Routing = {
      ...routing,
      assignees: Array.from({ length: 11 }, (_, index) => ({
        ...routing.assignees[2],
        id: 100 + index,
        fullName: `Person ${String(index).padStart(2, '0')}`,
      })),
    };
    const { fixture } = await render(many);

    expect(all('routing-row')).toHaveLength(10);
    button('pagination-next-btn').click();
    button('routing-filter-available-btn').click();
    button('pagination-next-btn').click();
    await settle(fixture);
    button('pagination-next-btn').click();
    await settle(fixture);
    expect(texts('routing-assignee-name-text')).toEqual(['Person 10']);

    await choose(fixture, 0, 'routing-set-unavailable-btn');
    expect(texts('pagination-summary-text')).toEqual(['Showing 1 to 10 of 10 Assignees']);
    expect(all('routing-row')).toHaveLength(10);
  });

  it('edits what somebody handles in the panel and sends only what changed', async () => {
    const { fixture, save, notifier } = await render();

    all('routing-edit-btn')[1].click();
    await settle(fixture);
    expect(texts('routing-panel-title-text')).toEqual(['Sam Assignee']);
    expect(texts('routing-panel-cover-text')).toEqual([
      'Only this person',
      'Nobody available',
      'Only this person',
      'Only this person',
    ]);
    expect(button('routing-panel-save-btn').disabled).toBe(true);

    all('routing-panel-checkbox')[0].click();
    all('routing-panel-checkbox')[1].click();
    await settle(fixture);
    expect(texts('routing-panel-gap-text')[0]).toContain(
      'nobody can take new requests for Hardware.',
    );
    button('routing-panel-save-btn').click();
    await settle(fixture);

    expect(save.mock.calls).toEqual([[[{ id: 3, subCategoryIds: [2, 3, 4] }]]]);
    expect(all('routing-panel')).toHaveLength(0);
    expect(texts('routing-coverage-text').slice(0, 2)).toEqual(['Nobody', '1 available']);
    expect(notifier.toasts()[0].message).toContain('The routing of Sam Assignee is saved.');
  });

  it('closes the panel without saving on Cancel, and keeps it open with the reason when saving fails', async () => {
    const { fixture, save } = await render(
      routing,
      vi.fn<Save>(() =>
        throwError(
          () =>
            new HttpErrorResponse({
              status: 400,
              error: {
                status: 400,
                errors: { assignees: ['One of the sub-categories does not exist.'] },
              },
            }),
        ),
      ),
    );

    all('routing-edit-btn')[0].click();
    await settle(fixture);
    all('routing-panel-unavailable-radio')[0].click();
    await settle(fixture);
    button('routing-panel-save-btn').click();
    await settle(fixture);
    expect(save).toHaveBeenCalledWith([{ id: 4, isAvailable: false }]);
    expect(texts('routing-panel-error-text')).toEqual([
      'One of the sub-categories does not exist.',
    ]);

    button('routing-panel-cancel-btn').click();
    await settle(fixture);
    expect(all('routing-panel')).toHaveLength(0);
    expect(texts('routing-availability-btn')[0]).not.toContain('Unavailable');
  });
});
