import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { THEME_STORAGE_KEY, ThemeService } from './theme.service';

/** A device whose dark setting and reduced motion the test decides, and can change while the app runs. */
function device(dark: boolean, still = false) {
  const listeners = new Set<() => void>();
  const scheme = {
    matches: dark,
    addEventListener: (_: string, listener: () => void) => listeners.add(listener),
    removeEventListener: (_: string, listener: () => void) => listeners.delete(listener),
  };
  vi.stubGlobal('matchMedia', (query: string) =>
    query.includes('color-scheme') ? scheme : { matches: still },
  );
  return (next: boolean) => {
    scheme.matches = next;
    listeners.forEach((listener) => listener());
  };
}

const root = document.documentElement;
const isDark = () => root.classList.contains('dark');

describe('ThemeService', () => {
  beforeEach(() => localStorage.clear());
  afterEach(() => {
    localStorage.clear();
    root.className = '';
    delete (document as { startViewTransition?: unknown }).startViewTransition;
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('follows the device until somebody chooses, also when the device changes', () => {
    const change = device(true);
    const service = TestBed.inject(ThemeService);
    expect(service.theme()).toBe('dark');
    expect(isDark()).toBe(true);

    change(false);

    expect(service.theme()).toBe('light');
    expect(isDark()).toBe(false);
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBeNull();
  });

  it('remembers a choice, which wins over the device from then on', () => {
    const change = device(false);
    const service = TestBed.inject(ThemeService);

    service.toggle();
    expect(service.theme()).toBe('dark');
    expect(isDark()).toBe(true);
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe('dark');

    change(false);
    expect(service.theme()).toBe('dark');

    service.toggle();
    expect(isDark()).toBe(false);
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe('light');
  });

  it('starts with the remembered choice, and ignores a value it does not know', () => {
    device(false);
    localStorage.setItem(THEME_STORAGE_KEY, 'dark');
    expect(TestBed.inject(ThemeService).theme()).toBe('dark');
    TestBed.resetTestingModule();

    localStorage.setItem(THEME_STORAGE_KEY, 'purple');
    expect(TestBed.inject(ThemeService).theme()).toBe('light');
  });

  it('changes with another tab', () => {
    device(false);
    const service = TestBed.inject(ThemeService);

    localStorage.setItem(THEME_STORAGE_KEY, 'dark');
    window.dispatchEvent(new StorageEvent('storage', { key: THEME_STORAGE_KEY }));

    expect(service.theme()).toBe('dark');
  });

  it('still changes when the browser blocks the storage', () => {
    device(false);
    const service = TestBed.inject(ThemeService);
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('blocked');
    });

    service.toggle();

    expect(isDark()).toBe(true);
  });

  it('spreads the new theme from the toggle, but changes at once for somebody who asked for less motion', () => {
    const reveal = vi.fn((update: () => void) => {
      update();
      return { ready: Promise.reject(new Error('skipped')) };
    });
    Object.assign(document, { startViewTransition: reveal });

    device(false);
    TestBed.inject(ThemeService).toggle(document.body);
    expect(reveal).toHaveBeenCalledTimes(1);
    expect(isDark()).toBe(true);
    TestBed.resetTestingModule();

    device(false, true);
    TestBed.inject(ThemeService).toggle(document.body);
    expect(reveal).toHaveBeenCalledTimes(1);
    expect(isDark()).toBe(false);
  });
});
