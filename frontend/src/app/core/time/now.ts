import { DestroyRef, Injectable, inject, signal } from '@angular/core';

const TICK_MS = 30_000;

/** The current time as a signal that moves every 30 seconds, so a countdown on screen keeps counting. */
@Injectable({ providedIn: 'root' })
export class Now {
  readonly value = signal(Date.now());

  constructor() {
    const timer = setInterval(() => this.value.set(Date.now()), TICK_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }
}
