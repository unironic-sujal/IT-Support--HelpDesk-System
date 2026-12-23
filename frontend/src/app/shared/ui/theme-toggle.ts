import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ThemeService } from '../../core/ui/theme.service';

/**
 * The light and dark switch: a small sky. By day the sun sits on the left with clouds passing; at night it slides across and is
 * eclipsed into a moon while the clouds sink and the stars come out. What it looks like hangs on the "dark" class of <html>, so
 * it is right from the first paint, before the app has started.
 */
@Component({
  selector: 'app-theme-toggle',
  template: `
    <button
      type="button"
      role="switch"
      class="theme-toggle"
      aria-label="Dark mode"
      [attr.aria-checked]="dark()"
      [attr.title]="dark() ? 'Switch to light mode' : 'Switch to dark mode'"
      (click)="theme.toggle(button)"
      #button
      data-testid="theme-toggle-btn"
    >
      <span class="night" aria-hidden="true"></span>
      <span class="stars" aria-hidden="true"><i></i><i></i><i></i><i></i><i></i></span>
      <span class="clouds" aria-hidden="true"><i></i><i></i><i></i><i></i></span>
      <span class="orb" aria-hidden="true">
        <span class="moon"><i></i><i></i><i></i></span>
      </span>
    </button>
  `,
  styles: `
    :host {
      display: inline-flex;
      flex-shrink: 0;
    }

    .theme-toggle {
      --spring: cubic-bezier(0.34, 1.45, 0.5, 1);
      --glide: cubic-bezier(0.22, 1, 0.36, 1);
      position: relative;
      width: 52px;
      height: 28px;
      overflow: hidden;
      border-radius: 999px;
      background: linear-gradient(170deg, #1d6fd8, #6db7f7);
      /* Above the page while the new theme spreads, so the sun is seen crossing instead of being cut by the circle. */
      view-transition-name: theme-toggle;
    }

    .theme-toggle::after {
      position: absolute;
      inset: 0;
      border-radius: inherit;
      box-shadow:
        inset 0 1px 3px rgb(8 12 48 / 0.45),
        inset 0 0 0 1px rgb(8 12 48 / 0.14);
      content: '';
    }

    span,
    i {
      position: absolute;
      display: block;
    }

    .night {
      inset: 0;
      background: linear-gradient(170deg, #0d0a26, #40278c);
      opacity: 0;
      transition: opacity 500ms ease;
    }

    .orb {
      top: 3px;
      left: 3px;
      width: 22px;
      height: 22px;
      overflow: hidden;
      border-radius: 50%;
      background: radial-gradient(circle at 34% 30%, #fff3b8, #ffd23f 45%, #ffae1a);
      box-shadow:
        0 0 0 4px rgb(255 255 255 / 0.16),
        0 0 0 9px rgb(255 255 255 / 0.1),
        0 1px 4px rgb(8 12 48 / 0.4);
      transition:
        transform 520ms var(--spring),
        box-shadow 500ms ease;
    }

    .moon {
      inset: 0;
      border-radius: 50%;
      background: radial-gradient(circle at 36% 30%, #ffffff, #d9d4ea 55%, #b3abcf);
      transform: translateX(105%);
      transition: transform 480ms var(--glide);
    }

    .moon i {
      border-radius: 50%;
      background: #a49bc4;
      box-shadow: inset 0 1px 1px rgb(40 30 80 / 0.4);
    }

    .moon i:nth-child(1) {
      top: 4px;
      left: 11px;
      width: 5px;
      height: 5px;
    }

    .moon i:nth-child(2) {
      top: 11px;
      left: 5px;
      width: 6px;
      height: 6px;
    }

    .moon i:nth-child(3) {
      top: 14px;
      left: 14px;
      width: 3px;
      height: 3px;
    }

    .clouds,
    .stars {
      inset: 0;
    }

    .clouds {
      transition:
        transform 520ms var(--glide),
        opacity 300ms ease;
    }

    .clouds i {
      border-radius: 50%;
      background: #fff;
    }

    .clouds i:nth-child(1) {
      right: -5px;
      bottom: -5px;
      width: 18px;
      height: 18px;
    }

    .clouds i:nth-child(2) {
      right: 8px;
      bottom: -8px;
      width: 15px;
      height: 15px;
    }

    .clouds i:nth-child(3) {
      right: 19px;
      bottom: -9px;
      width: 13px;
      height: 13px;
    }

    .clouds i:nth-child(4) {
      right: -7px;
      bottom: 2px;
      width: 17px;
      height: 17px;
      opacity: 0.45;
    }

    .stars i {
      width: 2px;
      height: 2px;
      border-radius: 50%;
      background: #fff;
      opacity: 0;
      transform: translateY(-10px) scale(0);
      transition:
        transform 480ms var(--spring),
        opacity 300ms ease;
    }

    .stars i:nth-child(1) {
      top: 6px;
      left: 8px;
    }

    .stars i:nth-child(2) {
      top: 14px;
      left: 14px;
      width: 3px;
      height: 3px;
    }

    .stars i:nth-child(3) {
      top: 20px;
      left: 7px;
    }

    .stars i:nth-child(4) {
      top: 5px;
      left: 20px;
    }

    .stars i:nth-child(5) {
      top: 20px;
      left: 21px;
      width: 1.5px;
      height: 1.5px;
    }

    :host-context(.dark) .night {
      opacity: 1;
    }

    :host-context(.dark) .orb {
      transform: translateX(24px);
      box-shadow:
        0 0 0 4px rgb(255 255 255 / 0.08),
        0 0 0 9px rgb(255 255 255 / 0.05),
        0 0 10px rgb(214 200 255 / 0.55);
    }

    :host-context(.dark) .moon {
      transform: none;
    }

    :host-context(.dark) .clouds {
      opacity: 0;
      transform: translateY(20px);
    }

    :host-context(.dark) .stars i {
      opacity: 0.95;
      transform: none;
    }

    :host-context(.dark) .stars i:nth-child(2) {
      transition-delay: 90ms;
    }

    :host-context(.dark) .stars i:nth-child(3) {
      transition-delay: 160ms;
    }

    :host-context(.dark) .stars i:nth-child(4) {
      transition-delay: 220ms;
    }

    :host-context(.dark) .stars i:nth-child(5) {
      transition-delay: 280ms;
    }

    /* The sun or the moon leans the way it will go. */
    @media (hover: hover) {
      .theme-toggle:hover .orb {
        transform: translateX(3px);
      }

      :host-context(.dark) .theme-toggle:hover .orb {
        transform: translateX(21px);
      }

      :host-context(.dark) .theme-toggle:hover .stars i {
        animation: twinkle 1.4s ease-in-out infinite alternate;
      }

      :host-context(.dark) .theme-toggle:hover .stars i:nth-child(even) {
        animation-delay: 500ms;
      }
    }

    @keyframes twinkle {
      to {
        opacity: 0.25;
      }
    }

    /* Windows high contrast removes the pictures, so the plain switch has to be enough. */
    @media (forced-colors: active) {
      .theme-toggle {
        border: 1px solid ButtonText;
      }

      .orb {
        background: ButtonText;
        forced-color-adjust: none;
      }

      .moon,
      .clouds,
      .stars {
        display: none;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ThemeToggle {
  protected readonly theme = inject(ThemeService);
  protected readonly dark = computed(() => this.theme.theme() === 'dark');
}
