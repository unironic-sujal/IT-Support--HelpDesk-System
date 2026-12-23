import { DOCUMENT, DestroyRef, Injectable, inject, signal } from '@angular/core';

export type Theme = 'light' | 'dark';

/** Where the choice is kept. public/theme-init.js reads the same key before the app starts. */
export const THEME_STORAGE_KEY = 'helpdesk.theme';

const REVEAL_MS = 560;
/** The colour a phone's browser gives its own bar: the brand in light, the top bar in dark. */
const BROWSER_BAR: Record<Theme, string> = { light: '#5300b7', dark: '#181421' };

/**
 * Light or dark. A choice made with the toggle is remembered on this device and wins; until somebody chooses, the app follows
 * the device and changes with it. The theme itself is one class on <html>, so no component needs to know which one is on.
 */
@Injectable({ providedIn: 'root' })
export class ThemeService {
  private readonly document = inject(DOCUMENT);
  private readonly window = this.document.defaultView;
  private readonly device = this.window?.matchMedia?.('(prefers-color-scheme: dark)');

  private readonly current = signal<Theme>(this.choice() ?? this.deviceTheme());
  readonly theme = this.current.asReadonly();

  constructor() {
    this.apply(this.current());

    const onDevice = () => {
      if (!this.choice()) {
        this.apply(this.deviceTheme());
      }
    };
    // Another tab changed it (a null key means the storage was cleared): the tabs stay alike.
    const onStorage = (event: StorageEvent) => {
      if (event.key === THEME_STORAGE_KEY || event.key === null) {
        this.apply(this.choice() ?? this.deviceTheme());
      }
    };
    this.device?.addEventListener('change', onDevice);
    this.window?.addEventListener('storage', onStorage);
    inject(DestroyRef).onDestroy(() => {
      this.device?.removeEventListener('change', onDevice);
      this.window?.removeEventListener('storage', onStorage);
    });
  }

  /** Changes to the other theme and remembers it. With an element, the new theme spreads over the page in a circle from there. */
  toggle(from?: Element): void {
    const next: Theme = this.current() === 'dark' ? 'light' : 'dark';
    try {
      this.window?.localStorage.setItem(THEME_STORAGE_KEY, next);
    } catch {
      // Storage is blocked or full: the theme still changes, it is only not remembered.
    }

    const still = this.window?.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
    if (!from || still || !this.document.startViewTransition) {
      this.apply(next);
      return;
    }

    const box = from.getBoundingClientRect();
    const x = box.left + box.width / 2;
    const y = box.top + box.height / 2;
    const { innerWidth, innerHeight } = this.window!;
    const radius = Math.hypot(Math.max(x, innerWidth - x), Math.max(y, innerHeight - y));

    this.document
      .startViewTransition(() => this.apply(next))
      .ready.then(() =>
        this.document.documentElement.animate(
          { clipPath: [`circle(0 at ${x}px ${y}px)`, `circle(${radius}px at ${x}px ${y}px)`] },
          { duration: REVEAL_MS, easing: 'cubic-bezier(0.4, 0, 0.2, 1)', pseudoElement: '::view-transition-new(root)' },
        ),
      )
      // A second press ends the first reveal early. The theme has changed all the same.
      .catch(() => undefined);
  }

  private apply(theme: Theme): void {
    const root = this.document.documentElement;
    // Everything changes in one step: hundreds of small colour fades at different speeds would look like a flicker.
    root.classList.add('theme-switching');
    root.classList.toggle('dark', theme === 'dark');
    void root.offsetHeight;
    root.classList.remove('theme-switching');

    this.document.querySelector('meta[name="theme-color"]')?.setAttribute('content', BROWSER_BAR[theme]);
    this.current.set(theme);
  }

  private choice(): Theme | null {
    try {
      const value = this.window?.localStorage.getItem(THEME_STORAGE_KEY);
      return value === 'dark' || value === 'light' ? value : null;
    } catch {
      return null;
    }
  }

  private deviceTheme(): Theme {
    return this.device?.matches ? 'dark' : 'light';
  }
}
