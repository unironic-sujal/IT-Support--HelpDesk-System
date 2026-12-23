import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { HistoryEntry } from '../../core/api/requests.models';
import { Icon } from '../../shared/ui/icon';
import { HistoryTone, buildHistory } from './history-view';

/** The colours of an item's icon, from the same palette as the status badges. */
const CIRCLE: Record<HistoryTone, string> = {
  neutral: 'bg-surface-container text-on-surface-variant',
  primary: 'bg-surface-variant text-primary',
  info: 'bg-info-container text-on-info-container',
  success: 'bg-success-container text-on-success-container',
  warning: 'bg-warning-container text-on-warning-container',
  error: 'bg-error-container text-on-error-container',
};

/**
 * The record of what happened to a request, newest first, as a timeline: a day heading, then an icon on a line for each
 * thing that happened, in words, with who did it and when. A hold that ended says how long it lasted.
 */
@Component({
  selector: 'app-request-history',
  imports: [DatePipe, Icon],
  template: `
    <article
      class="card flex flex-col gap-gutter-md p-gutter-lg"
      data-testid="request-history-card"
    >
      <h2
        class="border-b border-outline-variant pb-gutter-sm font-title text-title-lg text-on-surface"
      >
        Request history
      </h2>
      @for (group of groups(); track group.key) {
        <section class="flex flex-col gap-gutter-sm">
          <h3
            class="font-label text-label-md uppercase tracking-wide text-on-surface-variant"
            data-testid="request-history-day-text"
          >
            {{ group.label }}
          </h3>
          <ol class="flex flex-col">
            @for (item of group.items; track item.id; let last = $last) {
              <li
                class="relative flex gap-gutter-sm"
                [class.pb-gutter-md]="!last"
                [attr.data-tone]="item.tone"
                data-testid="request-history-item"
              >
                @if (!last) {
                  <span
                    class="absolute bottom-0 left-[13.5px] top-7 w-px bg-outline-variant"
                    aria-hidden="true"
                  ></span>
                }
                <span
                  class="relative flex h-7 w-7 shrink-0 items-center justify-center rounded-full"
                  [class]="circle[item.tone]"
                  aria-hidden="true"
                >
                  <app-icon [name]="item.icon" [size]="16" />
                </span>
                <div class="flex min-w-0 flex-col gap-0.5">
                  <span
                    class="break-words font-label text-label-lg text-on-surface"
                    data-testid="request-history-title-text"
                    >{{ item.title }}</span
                  >
                  @for (note of item.notes; track $index) {
                    <span
                      class="break-words whitespace-pre-line font-body text-body-sm text-on-surface-variant"
                      data-testid="request-history-note-text"
                      >{{ note }}</span
                    >
                  }
                  <span class="font-body text-body-sm tabular-nums text-on-surface-variant">
                    <span data-testid="request-history-actor-text">{{
                      item.automatic ? 'Automatic' : item.actor
                    }}</span>
                    ·
                    <time
                      [attr.datetime]="item.at"
                      [attr.title]="item.at | date: 'EEEE d MMMM y, HH:mm'"
                      >{{ item.at | date: 'HH:mm' }}</time
                    >
                  </span>
                </div>
              </li>
            }
          </ol>
        </section>
      }
    </article>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RequestHistory {
  readonly entries = input.required<HistoryEntry[]>();

  protected readonly circle = CIRCLE;
  protected readonly groups = computed(() => buildHistory(this.entries()));
}
