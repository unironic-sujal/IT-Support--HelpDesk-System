import { A11yModule } from '@angular/cdk/a11y';
import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { finalize } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { Routing, RoutingAssignee, RoutingChange } from '../core/api/routing.models';
import { RoutingService } from '../core/api/routing.service';
import { Avatar } from '../shared/ui/avatar';
import { Icon } from '../shared/ui/icon';
import { coverage, listOf, newGaps } from './routing-rules';

/** What one Assignee handles and whether they are available. Only what was changed is sent, so it cannot undo the work of another Admin. */
@Component({
  selector: 'app-routing-edit-panel',
  imports: [A11yModule, Avatar, Icon],
  template: `
    <div class="fixed inset-0 z-50 bg-scrim" data-testid="routing-panel-backdrop"></div>
    <div
      class="animate-enter fixed inset-y-0 right-0 z-50 flex w-full max-w-md flex-col border-l border-outline-variant bg-surface-container-lowest"
      role="dialog"
      aria-modal="true"
      aria-labelledby="routing-panel-title"
      cdkTrapFocus
      [cdkTrapFocusAutoCapture]="true"
      data-testid="routing-panel"
    >
      <header
        class="flex items-center gap-gutter-md border-b border-outline-variant px-gutter-lg py-gutter-md"
      >
        <app-avatar [name]="assignee().fullName" />
        <div class="flex min-w-0 flex-1 flex-col">
          <h2
            id="routing-panel-title"
            class="truncate font-title text-title-lg text-on-surface"
            data-testid="routing-panel-title-text"
          >
            {{ assignee().fullName }}
          </h2>
          <span class="truncate font-body text-body-sm text-on-surface-variant">{{
            assignee().email
          }}</span>
        </div>
        <button
          type="button"
          class="btn-ghost"
          (click)="close()"
          aria-label="Close"
          data-testid="routing-panel-close-btn"
        >
          <app-icon name="close" [size]="20" />
        </button>
      </header>

      <div class="flex flex-1 flex-col gap-gutter-lg overflow-y-auto p-gutter-lg">
        @if (error(); as message) {
          <div
            role="alert"
            class="flex items-start gap-gutter-sm rounded-md border border-error/30 bg-error-container p-gutter-md text-on-error-container"
          >
            <app-icon name="error" [size]="20" />
            <p class="font-body text-body-md" data-testid="routing-panel-error-text">
              {{ message }}
            </p>
          </div>
        }

        <fieldset class="flex flex-col gap-gutter-sm">
          <legend class="mb-gutter-sm font-title text-title-md text-on-surface">
            Availability
          </legend>
          <div class="grid grid-cols-2 gap-gutter-sm">
            @for (choice of [true, false]; track choice) {
              <label
                class="flex cursor-pointer items-center gap-gutter-sm rounded-sm border px-gutter-md py-2.5 font-label text-label-lg text-on-surface has-focus-visible:outline-2 has-focus-visible:outline-offset-2 has-focus-visible:outline-primary"
                [class]="
                  available() === choice
                    ? 'border-primary ring-1 ring-primary'
                    : 'border-outline-variant hover:bg-surface-container-low'
                "
              >
                <input
                  type="radio"
                  name="routing-availability"
                  class="sr-only"
                  [checked]="available() === choice"
                  (change)="available.set(choice)"
                  [attr.data-testid]="
                    choice ? 'routing-panel-available-radio' : 'routing-panel-unavailable-radio'
                  "
                />
                <span
                  aria-hidden="true"
                  class="h-2 w-2 shrink-0 rounded-full"
                  [class]="choice ? 'bg-success' : 'border-2 border-warning'"
                ></span>
                {{ choice ? 'Available' : 'Unavailable' }}
              </label>
            }
          </div>
          <p class="field-hint">
            {{
              available()
                ? 'New requests can go to this person.'
                : 'No new requests go to this person. They keep the ones they have.'
            }}
          </p>
        </fieldset>

        <fieldset>
          <legend class="mb-gutter-xs font-title text-title-md text-on-surface">
            Handles these sub-categories
          </legend>
          <ul class="divide-y divide-outline-variant">
            @for (item of rows(); track item.id) {
              <li>
                <label
                  class="flex cursor-pointer items-center gap-gutter-md py-2.5"
                  data-testid="routing-panel-row"
                >
                  <input
                    type="checkbox"
                    class="shrink-0 rounded-[4px] border-outline not-checked:bg-surface-container-lowest text-primary focus:ring-primary"
                    [checked]="item.chosen"
                    (change)="toggle(item.id)"
                    [attr.aria-label]="item.name"
                    [attr.aria-describedby]="'routing-panel-cover-' + item.id"
                    data-testid="routing-panel-checkbox"
                  />
                  <span class="flex min-w-0 flex-1 flex-col">
                    <span class="font-body text-body-md text-on-surface">{{ item.name }}</span>
                    @if (item.requiresApproval) {
                      <span class="font-body text-body-sm text-on-surface-variant"
                        >Needs approval first</span
                      >
                    }
                  </span>
                  <span
                    [id]="'routing-panel-cover-' + item.id"
                    class="shrink-0 text-right font-body text-body-sm tabular-nums"
                    [class]="item.gap ? 'font-semibold text-warning' : 'text-on-surface-variant'"
                    data-testid="routing-panel-cover-text"
                    >{{ item.cover }}</span
                  >
                </label>
              </li>
            }
          </ul>
        </fieldset>
      </div>

      <footer
        class="flex flex-col gap-gutter-md border-t border-outline-variant px-gutter-lg py-gutter-md"
      >
        <div role="status">
          @if (gaps(); as names) {
            <p
              class="flex items-start gap-gutter-sm rounded-md border border-warning/30 bg-warning-container px-gutter-md py-gutter-sm font-body text-body-sm text-on-warning-container"
              data-testid="routing-panel-gap-text"
            >
              <app-icon name="warning" [size]="18" />
              <span
                >After this, nobody can take new requests for {{ names }}. They would wait without
                an Assignee.</span
              >
            </p>
          }
        </div>
        <div class="flex justify-end gap-gutter-sm">
          <button
            type="button"
            class="btn-ghost"
            (click)="close()"
            [disabled]="saving()"
            data-testid="routing-panel-cancel-btn"
          >
            Cancel
          </button>
          <button
            type="button"
            class="btn-primary"
            (click)="save()"
            [disabled]="!dirty() || saving()"
            data-testid="routing-panel-save-btn"
          >
            {{ saving() ? 'Saving…' : 'Save changes' }}
          </button>
        </div>
      </footer>
    </div>
  `,
  host: { '(document:keydown.escape)': 'close()' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoutingEditPanel implements OnInit {
  private readonly routingService = inject(RoutingService);

  readonly routing = input.required<Routing>();
  readonly assignee = input.required<RoutingAssignee>();

  readonly saved = output<Routing>();
  readonly closed = output<void>();

  protected readonly available = signal(true);
  private readonly chosen = signal<ReadonlySet<number>>(new Set());
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);

  private readonly linksChanged = computed(() => {
    const before = this.assignee().subCategoryIds;
    return before.length !== this.chosen().size || before.some((id) => !this.chosen().has(id));
  });
  protected readonly dirty = computed(
    () => this.linksChanged() || this.available() !== this.assignee().isAvailable,
  );

  protected readonly rows = computed(() =>
    this.routing().subCategories.map((item) => {
      const chosen = this.chosen().has(item.id);
      const others = coverage(this.routing().assignees, item.id, this.assignee().id);
      const only = others === 0 && chosen && this.available();
      return {
        ...item,
        chosen,
        gap: others === 0 && !only,
        cover: only
          ? 'Only this person'
          : others === 0
            ? 'Nobody available'
            : `${others} ${others === 1 ? 'other' : 'others'} available`,
      };
    }),
  );

  protected readonly gaps = computed(() =>
    listOf(
      newGaps(this.routing(), {
        ...this.assignee(),
        isAvailable: this.available(),
        subCategoryIds: [...this.chosen()],
      }),
    ),
  );

  ngOnInit(): void {
    this.available.set(this.assignee().isAvailable);
    this.chosen.set(new Set(this.assignee().subCategoryIds));
  }

  protected toggle(id: number): void {
    const next = new Set(this.chosen());
    if (!next.delete(id)) {
      next.add(id);
    }
    this.chosen.set(next);
  }

  protected close(): void {
    if (!this.saving()) {
      this.closed.emit();
    }
  }

  protected save(): void {
    if (this.saving() || !this.dirty()) {
      return;
    }

    const change: RoutingChange = { id: this.assignee().id };
    if (this.available() !== this.assignee().isAvailable) {
      change.isAvailable = this.available();
    }
    if (this.linksChanged()) {
      change.subCategoryIds = [...this.chosen()].sort((a, b) => a - b);
    }

    this.saving.set(true);
    this.error.set(null);
    this.routingService
      .save([change])
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe({
        next: (routing) => this.saved.emit(routing),
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          this.error.set(
            Object.values(problem.errors ?? {}).flat()[0] ??
              problem.detail ??
              'The changes could not be saved.',
          );
        },
      });
  }
}
