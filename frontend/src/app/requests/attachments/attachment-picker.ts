import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  model,
  signal,
} from '@angular/core';
import { AttachmentsService } from '../../core/api/attachments.service';
import { Icon } from '../../shared/ui/icon';
import { checkFile, formatSize, iconFor } from './attachment-rules';

/**
 * Choose files to attach (design: raise_a_request, card 2). Every file is checked here for type, size, emptiness and contents, and the
 * server checks them again. Files that pass are listed and can be removed; the owner sends them.
 */
@Component({
  selector: 'app-attachment-picker',
  imports: [Icon],
  template: `
    <div class="flex flex-col gap-gutter-md" data-testid="attachment-picker">
      <div class="flex items-center justify-between gap-gutter-sm">
        <p
          class="font-body text-body-sm text-on-surface-variant"
          data-testid="attachment-picker-rules-text"
        >
          Up to {{ rules().maxFilesPerRequest }} files, {{ maxSize() }} each · {{ allowed() }}
        </p>
        <span
          role="status"
          class="inline-flex items-center rounded border border-outline-variant bg-surface-container px-gutter-sm py-0.5 font-label text-label-md tabular-nums text-on-surface"
          data-testid="attachment-picker-count-text"
        >
          {{ existingCount() + files().length }} / {{ rules().maxFilesPerRequest }}
        </span>
      </div>

      <label
        class="flex cursor-pointer flex-col items-center justify-center gap-gutter-xs rounded border border-dashed bg-surface-container-low p-gutter-lg text-center transition-colors focus-within:ring-2 focus-within:ring-primary"
        [class]="
          dragging()
            ? 'border-primary bg-surface-variant'
            : 'border-outline-variant hover:border-primary'
        "
        (dragover)="dragOver($event)"
        (dragleave)="dragging.set(false)"
        (drop)="drop($event)"
        data-testid="attachment-picker-drop"
      >
        <input
          #chooser
          type="file"
          multiple
          class="sr-only"
          [accept]="accept()"
          [disabled]="full()"
          (change)="chosen(chooser)"
          data-testid="attachment-picker-input"
        />
        <app-icon name="upload_file" [size]="24" class="text-primary" />
        <span class="font-label text-label-lg text-on-surface">{{
          full() ? 'The limit of files is reached' : 'Drop files here or click to browse'
        }}</span>
        <span class="font-body text-body-sm text-on-surface-variant"
          >Logs and screenshots help support diagnose faster</span
        >
      </label>

      @if (problems().length > 0) {
        <ul
          class="flex flex-col gap-gutter-xs rounded-sm border border-error/30 bg-error-container px-gutter-md py-gutter-sm"
          role="alert"
        >
          @for (problem of problems(); track $index) {
            <li
              class="font-body text-body-sm text-on-error-container"
              data-testid="attachment-picker-error-text"
            >
              {{ problem }}
            </li>
          }
        </ul>
      }

      @if (files().length > 0) {
        <ul class="flex flex-col gap-gutter-xs">
          @for (file of files(); track file) {
            <li
              class="flex items-center justify-between rounded border border-outline-variant bg-surface-container-lowest px-gutter-md py-gutter-sm"
              data-testid="attachment-picker-file"
            >
              <span class="flex min-w-0 items-center gap-gutter-sm">
                <app-icon
                  [name]="icon(file.name)"
                  [size]="18"
                  class="shrink-0 text-on-surface-variant"
                />
                <span
                  class="truncate font-mono text-mono-sm text-on-surface"
                  data-testid="attachment-picker-file-name-text"
                  >{{ file.name }}</span
                >
                <span
                  class="shrink-0 font-body text-body-sm tabular-nums text-on-surface-variant"
                  >{{ size(file.size) }}</span
                >
              </span>
              <button
                type="button"
                class="rounded p-1 text-on-surface-variant transition-colors hover:text-error"
                [attr.aria-label]="'Remove ' + file.name"
                (click)="remove(file)"
                data-testid="attachment-picker-remove-btn"
              >
                <app-icon name="close" [size]="18" />
              </button>
            </li>
          }
        </ul>
      }
    </div>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AttachmentPicker {
  private readonly service = inject(AttachmentsService);

  /** The files that passed the check and wait to be sent. */
  readonly files = model<File[]>([]);
  /** How many files the request already has, so the limit counts them. */
  readonly existingCount = input(0);

  protected readonly rules = this.service.rules;
  protected readonly problems = signal<string[]>([]);
  protected readonly dragging = signal(false);

  protected readonly full = computed(
    () => this.existingCount() + this.files().length >= this.rules().maxFilesPerRequest,
  );
  protected readonly accept = computed(() =>
    this.rules()
      .allowedExtensions.map((item) => `.${item}`)
      .join(','),
  );
  protected readonly allowed = computed(() => this.rules().allowedExtensions.join(', '));
  protected readonly maxSize = computed(() => formatSize(this.rules().maxFileSizeBytes));

  constructor() {
    this.service.loadRules();
  }

  protected icon = iconFor;
  protected size = formatSize;

  protected chosen(input: HTMLInputElement): void {
    const picked = Array.from(input.files ?? []);
    input.value = '';
    void this.add(picked);
  }

  protected dragOver(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(true);
  }

  protected drop(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(false);
    void this.add(Array.from(event.dataTransfer?.files ?? []));
  }

  protected remove(file: File): void {
    this.files.update((current) => current.filter((item) => item !== file));
    this.problems.set([]);
  }

  /** Checks each file in turn. Passing files are kept; the others each add one line saying why. */
  private async add(picked: File[]): Promise<void> {
    const problems: string[] = [];
    const accepted = [...this.files()];
    const rules = this.rules();

    for (const file of picked) {
      if (
        accepted.some(
          (item) =>
            item.name === file.name &&
            item.size === file.size &&
            item.lastModified === file.lastModified,
        )
      ) {
        problems.push(`${file.name}: already chosen.`);
        continue;
      }

      if (this.existingCount() + accepted.length >= rules.maxFilesPerRequest) {
        problems.push(
          `${file.name}: a request can have at most ${rules.maxFilesPerRequest} files.`,
        );
        continue;
      }

      const problem = await checkFile(file, rules);
      if (problem) {
        problems.push(`${file.name}: ${problem}`);
      } else {
        accepted.push(file);
      }
    }

    this.files.set(accepted);
    this.problems.set(problems);
  }
}
