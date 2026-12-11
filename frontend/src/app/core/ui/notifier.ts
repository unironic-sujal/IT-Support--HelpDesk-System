import { Injectable, signal } from '@angular/core';

export type ToastTone = 'info' | 'success' | 'error';

export interface Toast {
  id: number;
  message: string;
  tone: ToastTone;
}

const DISPLAY_MS = 5000;

/** Short messages shown at the bottom right. The ToastHost component renders them. */
@Injectable({ providedIn: 'root' })
export class Notifier {
  private nextId = 1;
  private readonly items = signal<Toast[]>([]);

  readonly toasts = this.items.asReadonly();

  show(message: string, tone: ToastTone = 'info'): void {
    const toast: Toast = { id: this.nextId++, message, tone };
    this.items.update((current) => [...current, toast].slice(-4));
    setTimeout(() => this.dismiss(toast.id), DISPLAY_MS);
  }

  success(message: string): void {
    this.show(message, 'success');
  }

  error(message: string): void {
    this.show(message, 'error');
  }

  dismiss(id: number): void {
    this.items.update((current) => current.filter((toast) => toast.id !== id));
  }
}
