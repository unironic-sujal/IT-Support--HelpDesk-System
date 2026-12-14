import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { Delta } from './chart-math';
import { KpiTile } from './kpi-tile';

async function render(inputs: { delta?: Delta | null; caption?: string; series?: number[] } = {}) {
  await TestBed.configureTestingModule({ imports: [KpiTile] }).compileComponents();
  const fixture = TestBed.createComponent(KpiTile);
  fixture.componentRef.setInput('testId', 'tile');
  fixture.componentRef.setInput('label', 'Requests raised');
  fixture.componentRef.setInput('value', '14');
  fixture.componentRef.setInput('context', 'vs the previous 30 days');
  for (const [name, value] of Object.entries(inputs)) {
    fixture.componentRef.setInput(name, value);
  }
  fixture.detectChanges();
  return fixture.nativeElement as HTMLElement;
}

const text = (element: HTMLElement, id: string) =>
  element.querySelector(`[data-testid="${id}"]`)?.textContent?.replace(/\s+/g, ' ').trim();

describe('KpiTile', () => {
  it('shows the figure and how it moved, in words and an arrow', async () => {
    const element = await render({ delta: { text: '+20%', direction: 'up', tone: 'good' } });

    expect(text(element, 'tile-value-text')).toBe('14');
    expect(text(element, 'tile-delta-text')).toContain('arrow_upward +20% vs the previous 30 days');
    expect(
      element.querySelector('[data-testid="tile-delta-text"] span.text-success'),
    ).not.toBeNull();
  });

  it('points down for a fall and colours a bad one as an error', async () => {
    const element = await render({ delta: { text: '−12%', direction: 'down', tone: 'bad' } });

    expect(text(element, 'tile-delta-text')).toContain('arrow_downward −12%');
    expect(element.querySelector('[data-testid="tile-delta-text"] span.text-error')).not.toBeNull();
  });

  it('has no arrow and no colour when nothing changed', async () => {
    const element = await render({
      delta: { text: 'No change', direction: 'flat', tone: 'neutral' },
    });

    expect(text(element, 'tile-delta-text')).not.toContain('arrow_');
    expect(text(element, 'tile-delta-text')).toContain('No change vs the previous 30 days');
  });

  it('says there is nothing to compare with instead of an invented change', async () => {
    const element = await render({ delta: null });

    expect(text(element, 'tile-delta-text')).toBe('Nothing to compare with yet');
  });

  it('shows a caption and a sparkline only when it has them', async () => {
    const bare = await render();
    expect(bare.querySelector('[data-testid="tile-caption-text"]')).toBeNull();
    expect(bare.querySelector('app-sparkline')).toBeNull();

    TestBed.resetTestingModule();
    const full = await render({ caption: '79% completion rate', series: [1, 2, 3] });
    expect(text(full, 'tile-caption-text')).toBe('79% completion rate');
    expect(full.querySelector('app-sparkline')).not.toBeNull();
  });
});
