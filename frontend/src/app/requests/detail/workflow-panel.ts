import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Observable, finalize } from 'rxjs';
import { toApiProblem } from '../../core/api/api-problem';
import { applyServerErrors } from '../../core/api/apply-server-errors';
import { HOLD_REASON_LABEL, HoldReason, RequestDetail } from '../../core/api/requests.models';
import { RequestsService } from '../../core/api/requests.service';
import { visibleError } from '../../core/forms/error-text';
import { Field } from '../../shared/ui/field';
import { Icon } from '../../shared/ui/icon';
import { IconName } from '../../shared/ui/icon-names';
import { Notifier } from '../../core/ui/notifier';

export type WorkflowPanelKind = 'hold' | 'resolve' | 'reopen' | 'approve' | 'reject';

interface PanelCopy {
  title: string;
  icon: IconName;
  tone: string;
  label: string;
  placeholder: string;
  submit: string;
  done: string;
}

const COPY: Record<WorkflowPanelKind, PanelCopy> = {
  hold: {
    title: 'Put request on hold (pauses SLA clock)',
    icon: 'pause_circle',
    tone: 'border-warning/30 bg-warning-container',
    label: 'Message to the requester',
    placeholder: 'What do you need from the requester?',
    submit: 'Confirm hold',
    done: 'The request is on hold and its SLA clock is paused.',
  },
  resolve: {
    title: 'Resolve request (stops SLA clock)',
    icon: 'task_alt',
    tone: 'border-success/30 bg-success-container',
    label: 'Resolution comment',
    placeholder: 'Describe what you did to fix this, so the requester can confirm it.',
    submit: 'Resolve request',
    done: 'The request is resolved.',
  },
  approve: {
    title: 'Approve this request',
    icon: 'check_circle',
    tone: 'border-success/30 bg-success-container',
    label: 'Note to the requester',
    placeholder: 'Optional. Anything the requester or the Assignee should know.',
    submit: 'Approve & auto-assign',
    done: 'The request is approved.',
  },
  reject: {
    title: 'Reject this request (closes it permanently)',
    icon: 'cancel',
    tone: 'border-error/30 bg-error-container',
    label: 'Why is it rejected?',
    placeholder: 'The requester reads this. A rejected request cannot be reopened.',
    submit: 'Reject request',
    done: 'The request is rejected and closed.',
  },
  reopen: {
    title: 'Reopen this request',
    icon: 'refresh',
    tone: 'border-info/30 bg-info-container',
    label: 'Why is it not fixed?',
    placeholder: 'Tell support what is still wrong. The SLA clock starts again.',
    submit: 'Reopen request',
    done: 'The request is open again.',
  },
};

const HOLD_REASONS: { value: HoldReason; label: string }[] = (['Information', 'ThirdParty', 'Approval'] as const).map((value) => ({
  value,
  label: HOLD_REASON_LABEL[value],
}));

/** What the words of a hold are for depends on why the request is on hold, and who reads them. */
const HOLD_COPY: Record<HoldReason, { label: string; placeholder: string; hint: string | null }> = {
  Information: { label: 'Message to the requester', placeholder: 'What do you need from the requester?', hint: null },
  ThirdParty: {
    label: 'Update for the requester',
    placeholder: 'Who or what are you waiting for?',
    hint: 'The requester reads this in the conversation.',
  },
  Approval: {
    label: 'Why does this need approval?',
    placeholder: 'Tell the Admin what needs approving and why.',
    hint: 'The Admin who decides reads this with the approval. The requester reads it in the conversation too.',
  },
};

/**
 * The inline panel under the header for the actions that need words: hold, resolve, reopen, approve and reject.
 * It sends the request's rowVersion, shows the API's message in place, and hands the updated request back.
 */
@Component({
  selector: 'app-workflow-panel',
  imports: [Field, Icon, ReactiveFormsModule],
  template: `
    <form
      [formGroup]="form"
      (ngSubmit)="submit()"
      novalidate
      class="flex flex-col gap-gutter-md rounded-md border p-gutter-lg animate-enter"
      [class]="copy().tone"
      data-testid="workflow-panel"
    >
      <h2 class="flex items-center gap-gutter-sm font-title text-title-md text-on-surface" data-testid="workflow-panel-title-text">
        <app-icon [name]="copy().icon" [size]="20" />
        {{ copy().title }}
      </h2>

      @if (formError(); as message) {
        <div role="alert" class="flex items-start gap-gutter-sm rounded-sm border border-error/30 bg-error-container px-gutter-md py-gutter-sm">
          <app-icon name="error" [size]="18" class="mt-0.5 text-on-error-container" />
          <span class="font-body text-body-sm text-on-error-container" data-testid="workflow-panel-error-text">{{ message }}</span>
        </div>
      }

      @if (kind() === 'hold') {
        <app-field label="Reason" [error]="visibleError(form.controls.holdReason, 'Reason')">
          <select class="field-control" formControlName="holdReason" data-testid="workflow-hold-reason-select">
            @for (option of holdReasons; track option.value) {
              <option [value]="option.value">{{ option.label }}</option>
            }
          </select>
        </app-field>
      }

      <app-field
        [label]="label()"
        [requirement]="required() ? 'Required' : 'Optional'"
        [error]="visibleError(form.controls.message, label())"
        [hint]="hint()"
        hintTestId="workflow-message-hint-text"
        [counter]="form.controls.message.value.length + ' / 2000'"
      >
        <textarea
          class="field-control min-h-24 resize-y"
          rows="3"
          maxlength="2000"
          formControlName="message"
          [placeholder]="placeholder()"
          data-testid="workflow-message-input"
        ></textarea>
      </app-field>

      <div class="flex flex-wrap justify-end gap-gutter-sm">
        <button type="button" class="btn-ghost" (click)="cancelled.emit()" [disabled]="submitting()" data-testid="workflow-cancel-btn">Cancel</button>
        <button type="submit" class="btn-primary" [disabled]="submitting()" data-testid="workflow-confirm-btn">
          @if (submitting()) {
            Saving…
          } @else {
            {{ copy().submit }}
          }
        </button>
      </div>
    </form>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class WorkflowPanel {
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly requestsService = inject(RequestsService);
  private readonly notifier = inject(Notifier);

  readonly kind = input.required<WorkflowPanelKind>();
  readonly request = input.required<RequestDetail>();

  /** The request after the change. */
  readonly done = output<RequestDetail>();
  readonly cancelled = output<void>();
  /** The request changed under the user (409): the page reloads it, the message stays in the panel. */
  readonly stale = output<void>();

  protected readonly visibleError = visibleError;
  protected readonly holdReasons = HOLD_REASONS;
  protected readonly copy = computed(() => COPY[this.kind()]);
  private readonly holdReasonValue = signal<HoldReason>('Information');
  protected readonly label = computed(() => (this.kind() === 'hold' ? HOLD_COPY[this.holdReasonValue()].label : this.copy().label));
  protected readonly placeholder = computed(() => (this.kind() === 'hold' ? HOLD_COPY[this.holdReasonValue()].placeholder : this.copy().placeholder));
  protected readonly hint = computed(() => (this.kind() === 'hold' ? HOLD_COPY[this.holdReasonValue()].hint : null));
  protected readonly submitting = signal(false);
  protected readonly formError = signal<string | null>(null);

  protected readonly form = this.formBuilder.group({
    holdReason: this.formBuilder.control<HoldReason>('Information'),
    message: ['', [Validators.maxLength(2000)]],
  });

  /** A resolution and a reopen reason are always needed; a hold message only when asking the requester. */
  protected readonly required = signal(true);

  constructor() {
    effect(() => {
      const kind = this.kind();
      this.form.controls.holdReason.setValue('Information');
      this.form.controls.message.reset('');
      this.formError.set(null);
      this.updateRequirement(kind);
    });

    this.form.controls.holdReason.valueChanges.subscribe((reason) => {
      this.holdReasonValue.set(reason);
      this.updateRequirement(this.kind());
    });
  }

  protected submit(): void {
    this.form.markAllAsTouched();
    if (this.form.invalid || this.submitting()) {
      return;
    }

    const request = this.request();
    const { holdReason, message } = this.form.getRawValue();
    const text = message.trim();
    this.formError.set(null);
    this.submitting.set(true);

    let call: Observable<RequestDetail>;
    switch (this.kind()) {
      case 'hold':
        call = this.requestsService.changeStatus(request.id, {
          toStatus: 'BlockedWaitingForApproval',
          holdReason,
          comment: text || undefined,
          rowVersion: request.rowVersion,
        });
        break;
      case 'resolve':
        call = this.requestsService.changeStatus(request.id, { toStatus: 'Resolved', comment: text, rowVersion: request.rowVersion });
        break;
      case 'reopen':
        call = this.requestsService.reopen(request.id, text, request.rowVersion);
        break;
      case 'approve':
        call = this.requestsService.approve(request.id, text || null, request.rowVersion);
        break;
      case 'reject':
        call = this.requestsService.reject(request.id, text, request.rowVersion);
        break;
    }

    call.pipe(finalize(() => this.submitting.set(false))).subscribe({
      next: (updated) => {
        this.notifier.success(this.copy().done);
        this.done.emit(updated);
      },
      error: (error: unknown) => {
        const problem = toApiProblem(error);
        // The API names the body field "comment" or "reason"; the one input here is "message".
        const fieldErrors = { ...problem, errors: remap(problem.errors) };
        const unmatched = applyServerErrors(this.form, fieldErrors);
        this.formError.set(unmatched.length > 0 ? unmatched.join(' ') : problem.status === 400 ? null : (problem.detail ?? 'The change could not be saved.'));
        if (problem.status === 409) {
          this.stale.emit();
        }
      },
    });
  }

  private updateRequirement(kind: WorkflowPanelKind): void {
    const needsMessage = kind === 'hold' ? this.form.controls.holdReason.value === 'Information' : kind !== 'approve';
    this.required.set(needsMessage);
    this.form.controls.message.setValidators(needsMessage ? [Validators.required, Validators.maxLength(2000)] : [Validators.maxLength(2000)]);
    this.form.controls.message.updateValueAndValidity({ emitEvent: false });
  }
}

function remap(errors: Record<string, string[]> | undefined): Record<string, string[]> | undefined {
  if (!errors) {
    return undefined;
  }

  const result: Record<string, string[]> = {};
  for (const [key, messages] of Object.entries(errors)) {
    const field = key === 'comment' || key === 'reason' ? 'message' : key;
    result[field] = [...(result[field] ?? []), ...messages];
  }
  return result;
}
