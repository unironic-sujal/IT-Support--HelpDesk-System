import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { Meter, MeterSegment } from './meter';

async function render(segments: MeterSegment[], inputs: { total?: number; label?: string } = {}) {
  await TestBed.configureTestingModule({ imports: [Meter] }).compileComponents();
  const fixture = TestBed.createComponent(Meter);
  fixture.componentRef.setInput('segments', segments);
  if (inputs.total !== undefined) {
    fixture.componentRef.setInput('total', inputs.total);
  }
  if (inputs.label !== undefined) {
    fixture.componentRef.setInput('label', inputs.label);
  }
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  return {
    element,
    bar: element.querySelector('[role="img"]')!,
    parts: Array.from(element.querySelectorAll<HTMLElement>('[role="img"] > span')),
  };
}

describe('Meter', () => {
  it('makes each part as wide as its share of the whole', async () => {
    const { parts } = await render([
      { value: 6, tone: 'ok', label: 'On track' },
      { value: 3, tone: 'risk', label: 'At risk' },
      { value: 1, tone: 'late', label: 'Overdue' },
    ]);

    expect(parts.map((part) => part.style.width)).toEqual(['60%', '30%', '10%']);
    expect(
      parts.map(
        (part) =>
          part.className.includes('bg-success') ||
          part.className.includes('bg-warning') ||
          part.className.includes('bg-error'),
      ),
    ).toEqual([true, true, true]);
  });

  it('draws nothing for a part of zero and leaves the rest of a larger whole as the track', async () => {
    const { parts } = await render(
      [
        { value: 0, tone: 'ok', label: 'None' },
        { value: 2, tone: 'brand', label: 'Some' },
      ],
      { total: 8 },
    );

    expect(parts).toHaveLength(1);
    expect(parts[0].style.width).toBe('25%');
  });

  it('never draws more than the whole when the parts add up to more than the total', async () => {
    const { parts } = await render(
      [
        { value: 6, tone: 'ok', label: 'A' },
        { value: 6, tone: 'risk', label: 'B' },
      ],
      { total: 4 },
    );

    expect(parts.map((part) => part.style.width)).toEqual(['50%', '50%']);
  });

  it('is named for a screen reader from its parts, or by the label it is given', async () => {
    const named = await render([
      { value: 6, tone: 'ok', label: 'On track' },
      { value: 0, tone: 'late', label: 'Overdue' },
    ]);
    expect(named.bar.getAttribute('aria-label')).toBe('On track 6, Overdue 0');

    TestBed.resetTestingModule();
    const labelled = await render([{ value: 1, tone: 'ok', label: 'On track' }], {
      label: '4 open requests, 1 overdue',
    });
    expect(labelled.bar.getAttribute('aria-label')).toBe('4 open requests, 1 overdue');
  });

  it('is an empty track when there is nothing in it', async () => {
    const { parts } = await render([{ value: 0, tone: 'ok', label: 'On track' }]);

    expect(parts).toHaveLength(0);
  });
});
