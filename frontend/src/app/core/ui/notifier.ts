import { Injectable, signal } from '@angular/core';

export type ToastTone = 'info' | 'success' | 'error';

/** One thing the person can do about the message, such as undoing it. */
export interface ToastAction {
  label: string;
  run: () => void;
}

export interface Toast {
  id: number;
  message: string;
  tone: ToastTone;
  action?: ToastAction;
}

const DISPLAY_MS = 5000;
/** A message with a button stays longer, so there is time to read it and reach the button. */
const DISPLAY_WITH_ACTION_MS = 10000;

/** Short messages shown at the bottom right. The ToastHost component renders them. */
@Injectable({ providedIn: 'root' })
export class Notifier {
  private nextId = 1;
  private readonly items = signal<Toast[]>([]);

  readonly toasts = this.items.asReadonly();

  show(message: string, tone: ToastTone = 'info', action?: ToastAction): void {
    const toast: Toast = { id: this.nextId++, message, tone, action };
    this.items.update((current) => [...current, toast].slice(-4));
    setTimeout(() => this.dismiss(toast.id), action ? DISPLAY_WITH_ACTION_MS : DISPLAY_MS);
  }

  success(message: string): void {
    this.show(message, 'success');
  }

  error(message: string): void {
    this.show(message, 'error');
  }

  act(toast: Toast): void {
    this.dismiss(toast.id);
    toast.action?.run();
  }

  dismiss(id: number): void {
    this.items.update((current) => current.filter((toast) => toast.id !== id));
  }
}
