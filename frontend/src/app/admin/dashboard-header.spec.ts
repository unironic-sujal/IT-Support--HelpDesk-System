import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { DashboardHeader } from './dashboard-header';

@Component({ template: '' })
class Blank {}

@Component({
  imports: [DashboardHeader],
  template: `<app-dashboard-header subheading="The subheading of the page."
    ><button type="button" data-testid="projected-action">Refresh</button></app-dashboard-header
  >`,
})
class Host {}

async function setup(url: string) {
  TestBed.configureTestingModule({
    providers: [
      provideRouter([
        { path: 'dashboard', component: Blank },
        { path: 'dashboard/trends', component: Blank },
      ]),
    ],
  });
  const fixture = TestBed.createComponent(Host);
  await TestBed.inject(Router).navigateByUrl(url);
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  const byId = (id: string) => element.querySelector<HTMLElement>(`[data-testid="${id}"]`)!;
  return { element, byId };
}

describe('DashboardHeader', () => {
  it('shows the title, the subheading the page gives and the action the page puts in', async () => {
    const { byId, element } = await setup('/dashboard');

    expect(byId('dashboard-title-text').textContent).toContain('Operations Dashboard');
    expect(element.textContent).toContain('The subheading of the page.');
    expect(byId('projected-action').textContent).toContain('Refresh');
  });

  it('marks Right now as the open tab on the dashboard', async () => {
    const { byId } = await setup('/dashboard');

    expect(byId('dashboard-tab-live-link').getAttribute('aria-current')).toBe('page');
    expect(byId('dashboard-tab-live-link').classList.contains('text-primary')).toBe(true);
    expect(byId('dashboard-tab-trends-link').getAttribute('aria-current')).toBeNull();
  });

  it('marks Trends, and only Trends, as the open tab on the trends page', async () => {
    const { byId } = await setup('/dashboard/trends');

    expect(byId('dashboard-tab-trends-link').getAttribute('aria-current')).toBe('page');
    expect(byId('dashboard-tab-trends-link').classList.contains('text-primary')).toBe(true);
    expect(byId('dashboard-tab-live-link').getAttribute('aria-current')).toBeNull();
    expect(byId('dashboard-tab-live-link').classList.contains('text-primary')).toBe(false);
  });

  it('links each tab to its own address, so a refresh lands on the same tab', async () => {
    const { byId } = await setup('/dashboard');

    expect(byId('dashboard-tab-live-link').getAttribute('href')).toBe('/dashboard');
    expect(byId('dashboard-tab-trends-link').getAttribute('href')).toBe('/dashboard/trends');
  });
});
