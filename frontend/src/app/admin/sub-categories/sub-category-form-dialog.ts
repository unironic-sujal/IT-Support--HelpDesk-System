import { A11yModule } from '@angular/cdk/a11y';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { finalize, startWith } from 'rxjs';
import { toApiProblem } from '../../core/api/api-problem';
import { applyServerErrors } from '../../core/api/apply-server-errors';
import { AdminSubCategory, FIELD_RULES, PRIORITY_RANK, SUB_CATEGORY_PRIORITIES } from '../../core/api/catalog-admin.models';
import { CatalogAdminService } from '../../core/api/catalog-admin.service';
import { FieldRule, Priority } from '../../core/api/requests.models';
import { visibleError } from '../../core/forms/error-text';
import { notBlank } from '../../core/forms/not-blank';
import { Field } from '../../shared/ui/field';
import { Icon } from '../../shared/ui/icon';

const DESCRIPTION_MAX = 500;

/** Adds a sub-category or edits one (US-3.2 AC1): name, description, priorities, approval and the request form's field rules. */
@Component({
  selector: 'app-sub-category-form-dialog',
  imports: [A11yModule, Field, Icon, ReactiveFormsModule],
  template: `
    <div class="fixed inset-0 z-50 flex items-center justify-center bg-inverse-surface/40 p-gutter-md" data-testid="subcat-form-backdrop">
      <div
        class="card flex max-h-[92vh] w-full max-w-2xl flex-col overflow-hidden"
        role="dialog"
        aria-modal="true"
        aria-labelledby="subcat-form-title"
        cdkTrapFocus
        [cdkTrapFocusAutoCapture]="true"
        data-testid="subcat-form-dialog"
      >
        <header class="flex items-center justify-between border-b border-outline-variant px-gutter-lg py-gutter-md">
          <h2 id="subcat-form-title" class="font-title text-title-lg text-on-surface" data-testid="subcat-form-title-text">
            {{ subCategory() ? 'Edit sub-category' : 'Add sub-category' }}
          </h2>
          <button type="button" class="btn-ghost" (click)="close()" aria-label="Close" data-testid="subcat-form-close-btn"><app-icon name="close" [size]="20" /></button>
        </header>

        <form class="flex flex-col gap-gutter-md overflow-y-auto p-gutter-lg" [formGroup]="form" (ngSubmit)="submit()" novalidate>
          @if (formError(); as message) {
            <div role="alert" class="flex items-start gap-gutter-sm rounded-md border border-error/30 bg-error-container p-gutter-md text-on-error-container">
              <app-icon name="error" [size]="20" />
              <p class="font-body text-body-md" data-testid="subcat-form-error-text">{{ message }}</p>
            </div>
          }

          @if (subCategory(); as existing) {
            <p class="rounded-md bg-surface-container-low p-gutter-md font-body text-body-sm text-on-surface-variant" data-testid="subcat-form-usage-text">
              @if (existing.requestCount === 0) {
                No request uses this sub-category yet.
              } @else {
                Used by {{ existing.requestCount }} {{ existing.requestCount === 1 ? 'request' : 'requests' }} ({{ existing.openRequestCount }} open).
              }
              A changed default priority only applies to new requests; existing requests keep theirs.
            </p>
          }

          <app-field label="Name" [error]="visibleError(form.controls.name, 'Name')">
            <input class="field-control" formControlName="name" autocomplete="off" maxlength="100" data-testid="subcat-form-name-input" />
          </app-field>

          <app-field
            label="Description"
            [counter]="descriptionLength() + ' / ' + descriptionMax"
            [error]="visibleError(form.controls.description, 'Description')"
            hint="Requesters read this when they choose the sub-category."
          >
            <textarea class="field-control min-h-[88px] resize-y" formControlName="description" rows="3" [attr.maxlength]="descriptionMax" data-testid="subcat-form-description-input"></textarea>
          </app-field>

          <label class="flex items-start gap-gutter-sm">
            <input type="checkbox" class="mt-1 rounded-[4px] border-outline-variant text-primary focus:ring-primary" formControlName="isOutage" data-testid="subcat-form-outage-checkbox" />
            <span class="flex flex-col">
              <span class="font-label text-label-lg text-on-surface">Outage</span>
              <span class="font-body text-body-sm text-on-surface-variant">
                An outage shows on the Dashboard until it is resolved. Its priority is locked to High and can be raised to Critical, never lowered.
              </span>
            </span>
          </label>

          <div class="grid grid-cols-1 gap-gutter-md sm:grid-cols-2">
            <app-field
              label="Default priority"
              [error]="priorityConflict() ?? visibleError(form.controls.defaultPriority, 'Default priority')"
              hint="Applied when a Requester picks this sub-category. Critical is never a default."
            >
              <select class="field-control" formControlName="defaultPriority" data-testid="subcat-form-default-select">
                @for (priority of priorities; track priority) {
                  <option [value]="priority">{{ priority }}</option>
                }
              </select>
            </app-field>

            <app-field
              label="Minimum priority"
              [error]="visibleError(form.controls.minimumPriority, 'Minimum priority')"
              hint="The least urgent priority a request can be set to."
            >
              <select class="field-control" formControlName="minimumPriority" data-testid="subcat-form-minimum-select">
                @for (priority of priorities; track priority) {
                  <option [value]="priority">{{ priority }}</option>
                }
              </select>
            </app-field>
          </div>

          <fieldset class="flex flex-col gap-gutter-md rounded-md border border-outline-variant p-gutter-md">
            <legend class="px-gutter-xs font-label text-label-lg text-on-surface">Request form</legend>
            <div class="grid grid-cols-1 gap-gutter-md sm:grid-cols-2">
              <app-field label="Asset tag" [error]="visibleError(form.controls.assetTagRule, 'Asset tag')">
                <select class="field-control" formControlName="assetTagRule" data-testid="subcat-form-assettag-select">
                  @for (rule of rules; track rule) {
                    <option [value]="rule">{{ rule }}</option>
                  }
                </select>
              </app-field>
              <app-field label="Device type" [error]="visibleError(form.controls.deviceTypeRule, 'Device type')">
                <select class="field-control" formControlName="deviceTypeRule" data-testid="subcat-form-devicetype-select">
                  @for (rule of rules; track rule) {
                    <option [value]="rule">{{ rule }}</option>
                  }
                </select>
              </app-field>
            </div>
            <label class="flex items-start gap-gutter-sm">
              <input type="checkbox" class="mt-1 rounded-[4px] border-outline-variant text-primary focus:ring-primary" formControlName="requiresTargetSystem" data-testid="subcat-form-targetsystem-checkbox" />
              <span class="flex flex-col">
                <span class="font-label text-label-lg text-on-surface">Ask for the system or application</span>
                <span class="font-body text-body-sm text-on-surface-variant">The Requester must name the system or application they need.</span>
              </span>
            </label>
            <label class="flex items-start gap-gutter-sm">
              <input type="checkbox" class="mt-1 rounded-[4px] border-outline-variant text-primary focus:ring-primary" formControlName="requiresVpnDetails" data-testid="subcat-form-vpn-checkbox" />
              <span class="flex flex-col">
                <span class="font-label text-label-lg text-on-surface">Ask for VPN details</span>
                <span class="font-body text-body-sm text-on-surface-variant">Start date, duration (1 to 3 months) and reason are all required.</span>
              </span>
            </label>
          </fieldset>

          <label class="flex items-start gap-gutter-sm">
            <input type="checkbox" class="mt-1 rounded-[4px] border-outline-variant text-primary focus:ring-primary" formControlName="requiresApproval" data-testid="subcat-form-approval-checkbox" />
            <span class="flex flex-col">
              <span class="font-label text-label-lg text-on-surface">Needs approval</span>
              <span class="font-body text-body-sm text-on-surface-variant">The request waits for the reporting manager (or an Admin) before any work starts.</span>
            </span>
          </label>

          <div class="flex flex-col gap-gutter-xs">
            <label class="flex items-start gap-gutter-sm">
              <input type="checkbox" class="mt-1 rounded-[4px] border-outline-variant text-primary focus:ring-primary" formControlName="isActive" data-testid="subcat-form-active-checkbox" />
              <span class="flex flex-col">
                <span class="font-label text-label-lg text-on-surface">Active</span>
                <span class="font-body text-body-sm text-on-surface-variant">A deactivated sub-category cannot be picked for new requests. It stays visible on existing ones.</span>
              </span>
            </label>
            @if (visibleError(form.controls.isActive, 'Active'); as message) {
              <p class="field-error" role="alert" data-testid="subcat-form-active-error-text">
                <app-icon name="error" [size]="16" class="mt-px" />
                <span>{{ message }}</span>
              </p>
            }
          </div>

          <div class="flex flex-wrap justify-end gap-gutter-sm">
            <button type="button" class="btn-ghost" (click)="close()" [disabled]="saving()" data-testid="subcat-form-cancel-btn">Cancel</button>
            <button type="submit" class="btn-primary" [disabled]="saving()" data-testid="subcat-form-submit-btn">
              <app-icon [name]="subCategory() ? 'save' : 'add'" [size]="18" />
              {{ saving() ? 'Saving…' : subCategory() ? 'Save changes' : 'Add sub-category' }}
            </button>
          </div>
        </form>
      </div>
    </div>
  `,
  host: { '(document:keydown.escape)': 'close()' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SubCategoryFormDialog implements OnInit {
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly catalog = inject(CatalogAdminService);
  private readonly destroyRef = inject(DestroyRef);

  /** The sub-category being edited. Empty means a new one. */
  readonly subCategory = input<AdminSubCategory | null>(null);

  readonly saved = output<AdminSubCategory>();
  readonly closed = output<void>();

  protected readonly priorities = SUB_CATEGORY_PRIORITIES;
  protected readonly rules = FIELD_RULES;
  protected readonly descriptionMax = DESCRIPTION_MAX;
  protected readonly visibleError = visibleError;
  protected readonly saving = signal(false);
  protected readonly formError = signal<string | null>(null);

  protected readonly form = this.formBuilder.group({
    name: ['', [Validators.required, notBlank, Validators.minLength(2), Validators.maxLength(100)]],
    description: ['', [Validators.required, notBlank, Validators.maxLength(DESCRIPTION_MAX)]],
    defaultPriority: this.formBuilder.control<Priority>('Medium', Validators.required),
    minimumPriority: this.formBuilder.control<Priority>('Low', Validators.required),
    requiresApproval: [false],
    assetTagRule: this.formBuilder.control<FieldRule>('Hidden', Validators.required),
    deviceTypeRule: this.formBuilder.control<FieldRule>('Hidden', Validators.required),
    requiresTargetSystem: [false],
    requiresVpnDetails: [false],
    isOutage: [false],
    isActive: [true],
  });

  private readonly values = toSignal(this.form.valueChanges.pipe(startWith(null)), { initialValue: null });

  protected readonly descriptionLength = computed(() => {
    this.values();
    return this.form.controls.description.value.length;
  });

  /** The default may not be less urgent than the minimum (US-3.2 AC5). The API says the same, this just says it sooner. */
  protected readonly priorityConflict = computed(() => {
    this.values();
    const { defaultPriority, minimumPriority } = this.form.getRawValue();
    return PRIORITY_RANK[defaultPriority] > PRIORITY_RANK[minimumPriority]
      ? `The default priority (${defaultPriority}) is lower than the minimum priority (${minimumPriority}). Raise the default or lower the minimum.`
      : null;
  });

  ngOnInit(): void {
    const existing = this.subCategory();
    if (existing) {
      this.form.patchValue({
        name: existing.name,
        description: existing.description,
        defaultPriority: existing.defaultPriority,
        minimumPriority: existing.minimumPriority,
        requiresApproval: existing.requiresApproval,
        assetTagRule: existing.assetTagRule,
        deviceTypeRule: existing.deviceTypeRule,
        requiresTargetSystem: existing.requiresTargetSystem,
        requiresVpnDetails: existing.requiresVpnDetails,
        isOutage: existing.isOutage,
        isActive: existing.isActive,
      });
    }

    this.lockPriorities(this.form.controls.isOutage.value);
    this.form.controls.isOutage.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((isOutage) => {
      if (isOutage) {
        this.form.patchValue({ defaultPriority: 'High', minimumPriority: 'High' });
      }

      this.lockPriorities(isOutage);
    });
  }

  protected close(): void {
    if (!this.saving()) {
      this.closed.emit();
    }
  }

  protected submit(): void {
    if (this.form.invalid || this.priorityConflict()) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    const payload = { ...value, name: value.name.trim(), description: value.description.trim() };
    const existing = this.subCategory();

    this.saving.set(true);
    this.formError.set(null);
    const request = existing ? this.catalog.update(existing.id, payload) : this.catalog.create(payload);

    request.pipe(finalize(() => this.saving.set(false))).subscribe({
      next: (saved) => this.saved.emit(saved),
      error: (error: unknown) => {
        const problem = toApiProblem(error);
        const unmatched = applyServerErrors(this.form, problem);
        const hasFieldErrors = Object.keys(problem.errors ?? {}).length > unmatched.length;
        this.formError.set(unmatched[0] ?? (hasFieldErrors ? null : (problem.detail ?? 'The sub-category could not be saved.')));
      },
    });
  }

  /** An outage is always High and High, so its two priority choices are shown but cannot be changed. */
  private lockPriorities(locked: boolean): void {
    for (const control of [this.form.controls.defaultPriority, this.form.controls.minimumPriority]) {
      if (locked) {
        control.disable({ emitEvent: false });
      } else {
        control.enable({ emitEvent: false });
      }
    }
  }
}
