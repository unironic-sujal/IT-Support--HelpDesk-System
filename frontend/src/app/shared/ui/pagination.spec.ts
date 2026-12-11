import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { Pagination } from './pagination';

async function render(page: number, pageSize: number, total: number) {
  await TestBed.configureTestingModule({ imports: [Pagination] }).compileComponents();
  const fixture = TestBed.createComponent(Pagination);
  fixture.componentRef.setInput('page', page);
  fixture.componentRef.setInput('pageSize', pageSize);
  fixture.componentRef.setInput('total', total);
  fixture.detectChanges();
  await fixture.whenStable();
  return fixture;
}

const text = (element: HTMLElement, id: string) => element.querySelector(`[data-testid="${id}"]`);

describe('Pagination', () => {
  it('summarises the visible range', async () => {
    const fixture = await render(2, 10, 24);

    expect(text(fixture.nativeElement, 'pagination-summary-text')?.textContent).toBe('Showing 11 to 20 of 24 requests');
  });

  it('says so when there is nothing to page', async () => {
    const fixture = await render(1, 10, 0);

    expect(text(fixture.nativeElement, 'pagination-summary-text')?.textContent).toBe('No requests');
    expect((text(fixture.nativeElement, 'pagination-next-btn') as HTMLButtonElement).disabled).toBe(true);
  });

  it('disables Previous on the first page and Next on the last', async () => {
    const first = await render(1, 10, 24);
    expect((text(first.nativeElement, 'pagination-previous-btn') as HTMLButtonElement).disabled).toBe(true);
    expect((text(first.nativeElement, 'pagination-next-btn') as HTMLButtonElement).disabled).toBe(false);

    const last = TestBed.createComponent(Pagination);
    last.componentRef.setInput('page', 3);
    last.componentRef.setInput('pageSize', 10);
    last.componentRef.setInput('total', 24);
    last.detectChanges();
    expect((text(last.nativeElement, 'pagination-next-btn') as HTMLButtonElement).disabled).toBe(true);
  });

  it('emits the next page when Next is clicked', async () => {
    const fixture = await render(1, 10, 24);
    const emitted: number[] = [];
    fixture.componentInstance.pageChange.subscribe((page) => emitted.push(page));

    (text(fixture.nativeElement, 'pagination-next-btn') as HTMLButtonElement).click();

    expect(emitted).toEqual([2]);
  });
});
