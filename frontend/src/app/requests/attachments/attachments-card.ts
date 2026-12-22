import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { finalize } from 'rxjs';
import { toApiProblem } from '../../core/api/api-problem';
import { AttachmentsService } from '../../core/api/attachments.service';
import { Attachment } from '../../core/api/requests.models';
import { Notifier } from '../../core/ui/notifier';
import { Icon } from '../../shared/ui/icon';
import { AttachmentPicker } from './attachment-picker';
import { AttachmentRemoveDialog } from './attachment-remove-dialog';
import { formatSize, iconFor } from './attachment-rules';

/**
 * The files on a request, with a download for each (design: request_details), for those who may a way to add more, and
 * for each file the server says they may remove, a remove button that asks first.
 */
@Component({
  selector: 'app-attachments-card',
  imports: [AttachmentPicker, AttachmentRemoveDialog, DatePipe, Icon],
  template: `
    <article class="card flex flex-col gap-gutter-md p-gutter-xl" data-testid="attachments-card">
      <header class="flex items-center justify-between">
        <h2 class="font-title text-title-lg text-on-surface">Attachments</h2>
        <span
          role="status"
          class="inline-flex items-center rounded border border-outline-variant bg-surface-container px-gutter-sm py-0.5 font-label text-label-md tabular-nums text-on-surface"
          data-testid="attachments-count-text"
        >
          {{ items().length }}
        </span>
      </header>

      @if (loadError(); as message) {
        <p
          class="font-body text-body-sm text-error"
          role="alert"
          data-testid="attachments-load-error-text"
        >
          {{ message }}
        </p>
      } @else if (items().length === 0 && !loading()) {
        <p
          class="font-body text-body-md text-on-surface-variant"
          data-testid="attachments-empty-text"
        >
          No files are attached.
        </p>
      } @else {
        <ul class="grid grid-cols-1 gap-gutter-sm sm:grid-cols-2">
          @for (item of items(); track item.id) {
            <li class="flex items-stretch gap-gutter-xs" data-testid="attachment-item">
              <button
                type="button"
                class="flex min-w-0 flex-1 items-center justify-between gap-gutter-sm rounded border border-outline-variant bg-surface-container-low px-gutter-md py-gutter-sm text-left transition-colors hover:border-primary disabled:opacity-60"
                [disabled]="downloading() === item.id"
                [attr.aria-label]="'Download ' + item.fileName"
                (click)="download(item)"
                data-testid="attachment-download-btn"
              >
                <span class="flex min-w-0 items-center gap-gutter-sm">
                  <app-icon
                    [name]="icon(item.fileName)"
                    [size]="18"
                    class="shrink-0 text-primary"
                  />
                  <span class="flex min-w-0 flex-col">
                    <span
                      class="truncate font-mono text-mono-sm text-on-surface"
                      data-testid="attachment-name-text"
                      >{{ item.fileName }}</span
                    >
                    <span
                      class="truncate font-body text-body-sm tabular-nums text-on-surface-variant"
                      data-testid="attachment-meta-text"
                    >
                      {{ size(item.sizeBytes) }} · {{ item.uploadedByName }} ·
                      {{ item.createdAt | date: 'd MMM yyyy' }}
                    </span>
                  </span>
                </span>
                <app-icon name="download" [size]="18" class="shrink-0 text-on-surface-variant" />
              </button>
              @if (item.canRemove) {
                <button
                  type="button"
                  class="flex w-10 shrink-0 items-center justify-center rounded border border-outline-variant text-on-surface-variant transition-colors hover:border-error hover:text-error focus-visible:outline-2 focus-visible:outline-primary"
                  [attr.aria-label]="'Remove ' + item.fileName"
                  title="Remove this file"
                  (click)="removing.set(item)"
                  data-testid="attachment-remove-btn"
                >
                  <app-icon name="delete" [size]="18" />
                </button>
              }
            </li>
          }
        </ul>
      }

      @if (downloadError(); as message) {
        <p
          class="font-body text-body-sm text-error"
          role="alert"
          data-testid="attachments-download-error-text"
        >
          {{ message }}
        </p>
      }

      @if (canAttach()) {
        <div class="flex flex-col gap-gutter-sm border-t border-outline-variant pt-gutter-md">
          <app-attachment-picker [(files)]="pending" [existingCount]="items().length" />

          @if (uploadError(); as message) {
            <p
              class="font-body text-body-sm text-error"
              role="alert"
              data-testid="attachments-error-text"
            >
              {{ message }}
            </p>
          }

          @if (pending().length > 0) {
            <div class="flex justify-end">
              <button
                type="button"
                class="btn-primary"
                [disabled]="uploading()"
                (click)="upload()"
                data-testid="attachments-upload-btn"
              >
                <app-icon name="attach_file" [size]="18" />
                {{
                  uploading()
                    ? 'Uploading…'
                    : pending().length === 1
                      ? 'Attach 1 file'
                      : 'Attach ' + pending().length + ' files'
                }}
              </button>
            </div>
          }
        </div>
      }
    </article>

    @if (removing(); as file) {
      <app-attachment-remove-dialog
        [requestId]="requestId()"
        [attachment]="file"
        (done)="removed(file)"
        (closed)="removing.set(null)"
      />
    }
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AttachmentsCard {
  private readonly service = inject(AttachmentsService);
  private readonly notifier = inject(Notifier);
  private readonly destroyRef = inject(DestroyRef);

  readonly requestId = input.required<number>();
  readonly canAttach = input(false);

  /** A file was added or removed, so the history on the page has a new line to show. */
  readonly changed = output<void>();

  protected readonly items = signal<Attachment[]>([]);
  protected readonly loading = signal(true);
  protected readonly loadError = signal<string | null>(null);
  protected readonly pending = signal<File[]>([]);
  protected readonly uploading = signal(false);
  protected readonly uploadError = signal<string | null>(null);
  protected readonly downloading = signal<number | null>(null);
  protected readonly downloadError = signal<string | null>(null);
  /** The file the person asked to remove, while the dialog asks them to be sure. */
  protected readonly removing = signal<Attachment | null>(null);

  protected icon = iconFor;
  protected size = formatSize;

  constructor() {
    queueMicrotask(() => this.load());
  }

  private load(): void {
    this.service
      .list(this.requestId())
      .pipe(
        finalize(() => this.loading.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (items) => this.items.set(items),
        error: (error: unknown) =>
          this.loadError.set(toApiProblem(error).detail ?? 'The files could not be loaded.'),
      });
  }

  protected upload(): void {
    if (this.uploading() || this.pending().length === 0) {
      return;
    }

    this.uploading.set(true);
    this.uploadError.set(null);
    const count = this.pending().length;

    this.service
      .upload(this.requestId(), this.pending())
      .pipe(
        finalize(() => this.uploading.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (items) => {
          this.items.set(items);
          this.pending.set([]);
          this.notifier.success(
            count === 1 ? 'The file was attached.' : `${count} files were attached.`,
          );
          this.changed.emit();
        },
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          this.uploadError.set(
            problem.errors
              ? Object.values(problem.errors).flat().join(' ')
              : (problem.detail ?? 'The files could not be attached.'),
          );
        },
      });
  }

  protected removed(item: Attachment): void {
    this.items.update((items) => items.filter((entry) => entry.id !== item.id));
    this.removing.set(null);
    this.downloadError.set(null);
    this.notifier.success('The file was removed.');
    this.changed.emit();
  }

  protected download(item: Attachment): void {
    this.downloading.set(item.id);
    this.downloadError.set(null);

    this.service
      .download(this.requestId(), item)
      .pipe(
        finalize(() => this.downloading.set(null)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        error: (error: unknown) =>
          this.downloadError.set(toApiProblem(error).detail ?? 'The file could not be downloaded.'),
      });
  }
}
