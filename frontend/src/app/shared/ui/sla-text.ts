import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { RequestStatus, Sla } from '../../core/api/requests.models';
import { slaView, SlaTone } from '../../core/format/sla';
import { Now } from '../../core/time/now';

export const SLA_TONE_TEXT: Record<SlaTone, string> = {
  ok: 'text-success',
  risk: 'text-error',
  late: 'text-error font-bold',
  idle: 'text-on-surface-variant',
};

/** The SLA state as text with the time left, for list rows. Never colour alone (US-14.4 AC5). */
@Component({
  selector: 'app-sla-text',
  template: `<span class="font-label text-label-md tabular-nums" [class]="toneClass()" data-testid="request-sla-text">{{ view().text }}</span>`,
  host: { class: 'inline-flex' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SlaText {
  private readonly now = inject(Now);

  readonly sla = input.required<Sla>();
  readonly status = input.required<RequestStatus>();

  protected readonly view = computed(() => slaView(this.sla(), this.status(), this.now.value()));
  protected readonly toneClass = computed(() => SLA_TONE_TEXT[this.view().tone]);
}
