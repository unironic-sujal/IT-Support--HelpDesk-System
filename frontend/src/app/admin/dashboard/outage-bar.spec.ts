import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { Outage } from '../../core/api/reports.models';
import { OutageBar } from './outage-bar';

const outage = (over: Partial<Outage>): Outage => ({
  id: 1,
  reference: 'IT-000001',
  title: 'Mail relay down',
  subCategoryId: 4,
  priority: 'High',
  assigneeName: 'Sam Assignee',
  slaState: 'OnTrack',
  remainingMinutes: 200,
  ...over,
});

async function render(outages: Outage[], resolved = 0) {
  await TestBed.configureTestingModule({
    imports: [OutageBar],
    providers: [provideRouter([])],
  }).compileComponents();
  const fixture = TestBed.createComponent(OutageBar);
  fixture.componentRef.setInput('outages', outages);
  fixture.componentRef.setInput('resolved', resolved);
  fixture.componentRef.setInput('listParams', { view: 'Open', subCategoryId: 4 });
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  return { fixture, element };
}

const one = (element: HTMLElement, id: string) =>
  element.querySelector<HTMLElement>(`[data-testid="${id}"]`);
const all = (element: HTMLElement, id: string) =>
  Array.from(element.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`));
const text = (element: HTMLElement, id: string) =>
  one(element, id)?.textContent?.replace(/\s+/g, ' ').trim();

const four = [
  outage({
    id: 1,
    reference: 'IT-000001',
    title: 'On track one',
    slaState: 'OnTrack',
    remainingMinutes: 200,
  }),
  outage({
    id: 2,
    reference: 'IT-000002',
    title: 'Late one',
    priority: 'Medium',
    slaState: 'Overdue',
    remainingMinutes: -30,
  }),
  outage({
    id: 3,
    reference: 'IT-000003',
    title: 'Risky one',
    priority: 'Critical',
    slaState: 'AtRisk',
    remainingMinutes: 20,
  }),
  outage({
    id: 4,
    reference: 'IT-000004',
    title: 'Held one',
    priority: 'Low',
    slaState: 'Paused',
    remainingMinutes: 0,
    assigneeName: null,
  }),
];

describe('OutageBar', () => {
  it('is one bar, however many outages are open, with the most urgent in full', async () => {
    const { element } = await render(four);

    expect(all(element, 'dashboard-outage-bar')).toHaveLength(1);
    expect(text(element, 'dashboard-outage-count-text')).toBe('4 open outages');
    expect(text(element, 'dashboard-outage-flags-text')).toBe(
      '1 past the deadline · 1 at risk · 1 not assigned',
    );
    expect(text(element, 'dashboard-outage-lead-text')).toBe(
      'IT-000002 · Late one · Assigned to Sam Assignee · SLA 30m overdue',
    );
    expect(one(element, 'dashboard-outage-lead-link')?.getAttribute('href')).toBe('/requests/2');
    expect(one(element, 'dashboard-outage-lead-link')?.textContent?.trim()).toBe(
      'Inspect most urgent',
    );
    expect(all(element, 'dashboard-outage-row')).toHaveLength(0);
  });

  it('opens the whole list, past the deadline first, then at risk, then on track, then on hold', async () => {
    const { fixture, element } = await render(four);
    const toggle = one(element, 'dashboard-outage-toggle-btn')!;
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    expect(toggle.textContent).toContain('Show all 4');

    toggle.click();
    fixture.detectChanges();

    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    expect(toggle.textContent).toContain('Hide list');
    expect(
      all(element, 'dashboard-outage-row-reference-text').map((item) => item.textContent?.trim()),
    ).toEqual(['IT-000002', 'IT-000003', 'IT-000001', 'IT-000004']);
    expect(
      all(element, 'dashboard-outage-row-sla-text').map((item) => item.textContent?.trim()),
    ).toEqual(['SLA 30m overdue', 'SLA 20m left', 'SLA 3h 20m left', 'SLA paused']);
    expect(
      all(element, 'dashboard-outage-row-assignee-text').map((item) => item.textContent?.trim()),
    ).toEqual([
      'Assigned to Sam Assignee',
      'Assigned to Sam Assignee',
      'Assigned to Sam Assignee',
      'Not assigned yet',
    ]);
    expect(
      all(element, 'dashboard-outage-row-inspect-link').map((item) => item.getAttribute('href')),
    ).toEqual(['/requests/2', '/requests/3', '/requests/1', '/requests/4']);
    expect(one(element, 'dashboard-outage-list-link')?.getAttribute('href')).toBe(
      '/admin/requests?view=Open&subCategoryId=4',
    );
    expect(toggle.getAttribute('aria-controls')).toBe(one(element, 'dashboard-outage-panel')?.id);

    toggle.click();
    fixture.detectChanges();
    expect(all(element, 'dashboard-outage-row')).toHaveLength(0);
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
  });

  it('puts the higher priority first among outages in the same state', async () => {
    const { element } = await render([
      outage({
        id: 1,
        reference: 'IT-000001',
        priority: 'Low',
        slaState: 'AtRisk',
        remainingMinutes: 5,
      }),
      outage({
        id: 2,
        reference: 'IT-000002',
        priority: 'Critical',
        slaState: 'AtRisk',
        remainingMinutes: 50,
      }),
    ]);

    expect(text(element, 'dashboard-outage-lead-text')).toContain('IT-000002');
  });

  it('has no list button for a single outage, since the bar already shows all of it', async () => {
    const { element } = await render([
      outage({ id: 7, reference: 'IT-000007', slaState: 'AtRisk', remainingMinutes: 75 }),
    ]);

    expect(text(element, 'dashboard-outage-count-text')).toBe('1 open outage');
    expect(text(element, 'dashboard-outage-lead-text')).toBe(
      'IT-000007 · Mail relay down · Assigned to Sam Assignee · SLA 1h 15m left',
    );
    expect(one(element, 'dashboard-outage-lead-link')?.textContent?.trim()).toBe('Inspect outage');
    expect(one(element, 'dashboard-outage-toggle-btn')).toBeNull();
    expect(text(element, 'dashboard-outage-flags-text')).toBe('1 at risk');
  });

  it('shows no warning flags when every outage is on track and assigned', async () => {
    const { element } = await render([outage({})]);

    expect(one(element, 'dashboard-outage-flags-text')).toBeNull();
  });

  it('announces itself as an alert while an outage is open', async () => {
    const { element } = await render([outage({})]);

    expect(element.querySelector('[role="alert"]')).not.toBeNull();
  });

  it('is a quiet line when nothing is open, with the outages resolved so far', async () => {
    const some = await render([], 3);
    expect(text(some.element, 'dashboard-outage-none-text')).toBe(
      'No open outages. 3 outages resolved to date.',
    );
    expect(some.element.querySelector('[role="alert"]')).toBeNull();

    TestBed.resetTestingModule();
    const one_ = await render([], 1);
    expect(text(one_.element, 'dashboard-outage-none-text')).toBe(
      'No open outages. 1 outage resolved to date.',
    );

    TestBed.resetTestingModule();
    const none = await render([], 0);
    expect(text(none.element, 'dashboard-outage-none-text')).toBe(
      'No open outages. Nothing is down.',
    );
  });
});
