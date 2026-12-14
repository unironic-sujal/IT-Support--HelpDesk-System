import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

export type MeterTone = 'ok' | 'risk' | 'late' | 'idle' | 'brand' | 'info';

export interface MeterSegment {
  value: number;
  tone: MeterTone;
  /** What the part is, for the screen reader: "On track". */
  label: string;
}

const TONE_CLASSES: Record<MeterTone, string> = {
  ok: 'bg-success',
  risk: 'bg-warning',
  late: 'bg-error',
  idle: 'bg-outline',
  brand: 'bg-chart-1',
  info: 'bg-info',
};

/**
 * One whole split into parts, as a thin bar: the parts are as wide as their share of the whole, a 2px gap of surface between them,
 * and what is left of the whole stays as the track. It prints no text; the figures sit beside it, and the bar is named for screen readers.
 */
@Component({
  selector: 'app-meter',
  template: `
    <div
      class="flex w-full gap-[2px] overflow-hidden rounded-full bg-surface-container-high"
      [class]="size() === 'md' ? 'h-2' : 'h-1.5'"
      role="img"
      [attr.aria-label]="name()"
    >
      @for (part of parts(); track part.label) {
        <span
          class="block h-full min-w-[3px] shrink-0 transition-[width] duration-state-change ease-state-change"
          [class]="part.classes"
          [style.width.%]="part.width"
        ></span>
      }
    </div>
  `,
  host: { class: 'block w-full' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Meter {
  readonly segments = input.required<MeterSegment[]>();
  /** The size of the whole. Without it the whole is the sum of the parts. */
  readonly total = input<number | null>(null);
  readonly size = input<'sm' | 'md'>('md');
  /** Replaces the spoken name, which is otherwise "On track 8, At risk 2". */
  readonly label = input<string | null>(null);

  protected readonly parts = computed(() => {
    const items = this.segments().filter((segment) => segment.value > 0);
    const whole = Math.max(
      this.total() ?? 0,
      items.reduce((sum, segment) => sum + segment.value, 0),
    );
    return items.map((segment) => ({
      label: segment.label,
      classes: TONE_CLASSES[segment.tone],
      width: whole === 0 ? 0 : (segment.value / whole) * 100,
    }));
  });

  protected readonly name = computed(
    () =>
      this.label() ??
      this.segments()
        .map((segment) => `${segment.label} ${segment.value}`)
        .join(', '),
  );
}
