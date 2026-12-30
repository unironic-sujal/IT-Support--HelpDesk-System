import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { AvailabilityNote } from './availability-note';

function render(available: boolean, subCategories: string[]) {
  const fixture = TestBed.createComponent(AvailabilityNote);
  fixture.componentRef.setInput('available', available);
  fixture.componentRef.setInput('subCategories', subCategories);
  fixture.detectChanges();
  const find = (id: string) =>
    (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>(`[data-testid="${id}"]`)!;
  return {
    status: find('availability-status-text').textContent?.replace(/\s+/g, ' ').trim(),
    detail: find('availability-detail-text').textContent?.trim(),
    warns: find('availability-note').classList.contains('bg-warning-container'),
    controls: (fixture.nativeElement as HTMLElement).querySelectorAll('button, input, a').length,
  };
}

describe('AvailabilityNote', () => {
  it('names the sub-categories new requests come from', () => {
    const note = render(true, ['Hardware', 'Network / Wi-Fi']);

    expect(note.status).toContain('Available');
    expect(note.detail).toBe('New requests can be assigned to you for: Hardware, Network / Wi-Fi.');
    expect(note.warns).toBe(false);
  });

  it('says that nothing new comes while the Assignee is unavailable, whatever they handle', () => {
    const note = render(false, ['Hardware']);

    expect(note.status).toContain('Unavailable');
    expect(note.detail).toContain('New requests are not assigned to you automatically.');
    expect(note.detail).not.toContain('Hardware');
    expect(note.warns).toBe(true);
  });

  it('says why nothing comes to an available Assignee without a sub-category', () => {
    const note = render(true, []);

    expect(note.status).toContain('Available');
    expect(note.detail).toContain('No sub-categories are linked to you');
    expect(note.warns).toBe(true);
  });

  it('has nothing to press: only an Admin changes it', () => {
    expect(render(false, []).controls).toBe(0);
  });
});
