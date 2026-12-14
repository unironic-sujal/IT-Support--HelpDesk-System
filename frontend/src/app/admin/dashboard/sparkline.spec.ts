import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { Sparkline } from './sparkline';

async function render(values: number[], tone: 'created' | 'resolved' = 'created') {
  await TestBed.configureTestingModule({ imports: [Sparkline] }).compileComponents();
  const fixture = TestBed.createComponent(Sparkline);
  fixture.componentRef.setInput('values', values);
  fixture.componentRef.setInput('tone', tone);
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  return { element, paths: Array.from(element.querySelectorAll('path')) };
}

describe('Sparkline', () => {
  it('draws the values as a line from the left to the right edge, the highest value at the top', async () => {
    const { paths, element } = await render([0, 5, 10]);

    expect(element.querySelector('svg')?.getAttribute('aria-hidden')).toBe('true');
    expect(paths[1].getAttribute('d')).toBe('M0 28 L60 16 L120 4');
    expect(paths[0].getAttribute('d')).toBe('M0 28 L60 16 L120 4 L120 28 L0 28 Z');
  });

  it('keeps a flat line on the baseline when every value is zero', async () => {
    const { paths } = await render([0, 0, 0]);

    expect(paths[1].getAttribute('d')).toBe('M0 28 L60 28 L120 28');
  });

  it('draws nothing for fewer than two values, which make no trend', async () => {
    expect((await render([])).paths).toHaveLength(0);

    TestBed.resetTestingModule();
    expect((await render([4])).paths).toHaveLength(0);
  });

  it('wears the colour of its series', async () => {
    const created = await render([1, 2], 'created');
    expect(created.paths[1].getAttribute('class')).toBe('stroke-chart-1');

    TestBed.resetTestingModule();
    const resolved = await render([1, 2], 'resolved');
    expect(resolved.paths[1].getAttribute('class')).toBe('stroke-chart-2');
  });
});
