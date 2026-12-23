import { ComponentFixture, TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { HistoryEntry } from '../../core/api/requests.models';
import { RequestHistory } from './request-history';

/** A moment on one fixed day, so a test never straddles midnight. */
const at = (hour: number, minute = 0): string => new Date(2026, 5, 15, hour, minute).toISOString();

const entry = (id: number, over: Partial<HistoryEntry>): HistoryEntry => ({
  id,
  eventType: 'StatusChanged',
  oldValue: null,
  newValue: null,
  reason: null,
  actorName: 'Sam Assignee',
  createdAt: at(10),
  ...over,
});

function setup(entries: HistoryEntry[]) {
  TestBed.configureTestingModule({});
  const fixture: ComponentFixture<RequestHistory> = TestBed.createComponent(RequestHistory);
  fixture.componentRef.setInput('entries', entries);
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  const all = (id: string) =>
    Array.from(element.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`));
  const text = (node: HTMLElement) => node.textContent?.replace(/\s+/g, ' ').trim() ?? '';
  return { fixture, element, all, text };
}

describe('RequestHistory', () => {
  it('lists the newest first, each with its icon, a line to the next, who did it and the time', () => {
    const { all, text, element } = setup([
      entry(1, {
        eventType: 'Created',
        newValue: 'New',
        actorName: 'Ravi Requester',
        createdAt: at(9, 0),
      }),
      entry(2, {
        eventType: 'Assigned',
        newValue: 'Sam Assignee',
        reason: 'Assigned automatically',
        actorName: 'System',
        createdAt: at(9, 1),
      }),
      entry(3, { oldValue: 'New', newValue: 'InProgress', createdAt: at(11, 0) }),
    ]);

    const items = all('request-history-item');
    expect(items).toHaveLength(3);
    expect(all('request-history-title-text').map(text)).toEqual([
      'Work started',
      'Assigned to Sam Assignee',
      'Request created',
    ]);
    expect(all('request-history-actor-text').map(text)).toEqual([
      'Sam Assignee',
      'Automatic',
      'Ravi Requester',
    ]);
    expect(all('request-history-note-text').map(text)).toEqual(['Assigned automatically']);
    expect(items.map((item) => item.dataset['tone'])).toEqual(['info', 'primary', 'primary']);
    expect(element.querySelectorAll('app-icon')).toHaveLength(3);
    expect(element.querySelectorAll('time')).toHaveLength(3);
    // The line runs from each icon to the next one, so the last has none.
    expect(items.map((item) => item.querySelector('.bg-outline-variant') !== null)).toEqual([
      true,
      true,
      false,
    ]);
  });

  it('puts a heading above each day', () => {
    const { all, text } = setup([
      entry(1, {
        eventType: 'Created',
        createdAt: new Date(Date.now() - 3 * 24 * 60 * 60_000).toISOString(),
      }),
      entry(2, { oldValue: 'New', newValue: 'InProgress', createdAt: new Date().toISOString() }),
    ]);

    const days = all('request-history-day-text').map(text);
    expect(days).toHaveLength(2);
    expect(days[0]).toBe('Today');
    expect(days[1]).not.toBe('Today');
  });

  it('says how long a hold lasted, and why it began', () => {
    const { all, text } = setup([
      entry(1, {
        oldValue: 'InProgress',
        newValue: 'BlockedWaitingForApproval',
        reason: 'Information',
        createdAt: at(8, 0),
      }),
      entry(2, {
        oldValue: 'BlockedWaitingForApproval',
        newValue: 'InProgress',
        createdAt: at(10, 10),
      }),
    ]);

    expect(all('request-history-title-text').map(text)).toEqual(['Work resumed', 'Put on hold']);
    expect(all('request-history-note-text').map(text)).toEqual([
      'On hold for 2 h 10 min',
      'Waiting for information from the requester',
    ]);
  });

  it('shows a new entry when the entries change', () => {
    const { fixture, all, text } = setup([entry(1, { eventType: 'Created' })]);
    expect(all('request-history-item')).toHaveLength(1);

    fixture.componentRef.setInput('entries', [
      entry(1, { eventType: 'Created' }),
      entry(2, { eventType: 'AttachmentAdded', newValue: 'screen.png' }),
    ]);
    fixture.detectChanges();

    expect(all('request-history-title-text').map(text)).toEqual([
      'File added: screen.png',
      'Request created',
    ]);
  });
});
