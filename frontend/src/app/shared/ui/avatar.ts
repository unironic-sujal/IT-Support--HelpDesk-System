import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

export function initialsOf(name: string): string {
  const parts = name.trim().split(/\s+/).filter(Boolean);
  if (parts.length === 0) {
    return '?';
  }

  const first = parts[0][0];
  const last = parts.length > 1 ? parts[parts.length - 1][0] : (parts[0][1] ?? '');
  return (first + last).toUpperCase();
}

@Component({
  selector: 'app-avatar',
  template: `<span class="font-label text-label-md text-primary">{{ initials() }}</span>`,
  host: { class: 'flex h-8 w-8 shrink-0 items-center justify-center rounded-sm border border-outline-variant bg-surface-container', 'aria-hidden': 'true' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Avatar {
  readonly name = input.required<string>();

  protected readonly initials = computed(() => initialsOf(this.name()));
}
