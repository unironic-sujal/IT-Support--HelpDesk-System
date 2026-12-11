import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AbstractControl, NonNullableFormBuilder, ReactiveFormsModule, ValidatorFn, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { applyServerErrors } from '../core/api/apply-server-errors';
import { CatalogService } from '../core/api/catalog.service';
import {
  CreateRequestPayload,
  DEVICE_TYPES,
  DeviceType,
  FieldRule,
  SubCategory,
} from '../core/api/requests.models';
import { RequestsService } from '../core/api/requests.service';
import { visibleError } from '../core/forms/error-text';
import { formatSlaTarget } from '../core/format/duration';
import { PriorityBadge } from '../shared/badges/priority-badge';
import { Field } from '../shared/ui/field';
import { Icon } from '../shared/ui/icon';
import { PageHeader } from '../shared/ui/page-header';
import { ASSET_TAG_PATTERN, planFields } from './new-request-rules';

@Component({
  selector: 'app-new-request-page',
  imports: [Field, Icon, PageHeader, PriorityBadge, ReactiveFormsModule, RouterLink],
  templateUrl: './new-request-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NewRequestPage {
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly catalog = inject(CatalogService);
  private readonly requestsService = inject(RequestsService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly visibleError = visibleError;
  protected readonly formatSlaTarget = formatSlaTarget;
  protected readonly deviceTypes = DEVICE_TYPES;
  protected readonly subCategories = signal<SubCategory[]>([]);
  protected readonly selected = signal<SubCategory | null>(null);
  protected readonly plan = computed(() => planFields(this.selected()));
  protected readonly submitting = signal(false);
  protected readonly loadError = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);

  protected readonly form = this.formBuilder.group({
    subCategoryId: this.formBuilder.control<number | null>(null, Validators.required),
    title: ['', [Validators.required, Validators.minLength(5), Validators.maxLength(150)]],
    description: ['', [Validators.required, Validators.minLength(10), Validators.maxLength(2000)]],
    assetTag: [''],
    deviceType: this.formBuilder.control<DeviceType | null>(null),
    targetSystem: [''],
  });

  constructor() {
    this.form.controls.subCategoryId.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((id) => this.onSubCategoryChange(id));

    this.catalog.getSubCategories().subscribe({
      next: (items) => {
        this.subCategories.set(items);
        const wanted = Number(this.route.snapshot.queryParamMap.get('subCategoryId'));
        if (items.some((item) => item.id === wanted)) {
          this.form.controls.subCategoryId.setValue(wanted);
        }
      },
      error: (error: unknown) =>
        this.loadError.set(toApiProblem(error).detail ?? 'The sub-categories could not be loaded.'),
    });
  }

  protected approvalLabel(subCategory: SubCategory): string {
    return subCategory.requiresApproval ? 'Required (Manager)' : 'Not required';
  }

  /** Why the priority is what it is, in the words of the sub-category's own rules. */
  protected ruleNote(subCategory: SubCategory): string {
    const notes = ['Priority is set automatically from the sub-category and cannot be overridden on creation.'];

    if (subCategory.minimumPriority === 'High' || subCategory.minimumPriority === 'Critical') {
      notes.push(`It can be raised to Critical by an Assignee or Admin, but never lowered below ${subCategory.minimumPriority}.`);
    }
    if (subCategory.requiresApproval) {
      notes.push('Your reporting manager approves this request first; work starts after the approval.');
    }

    return notes.join(' ');
  }

  protected counter(value: string, max: number): string {
    return `${value.length} / ${max}`;
  }

  protected submit(): void {
    if (this.form.invalid || this.plan().blocked) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    const plan = this.plan();
    const payload: CreateRequestPayload = {
      title: value.title.trim(),
      description: value.description.trim(),
      subCategoryId: value.subCategoryId as number,
      assetTag: plan.assetTag === 'Hidden' ? null : value.assetTag.trim() || null,
      deviceType: plan.deviceType === 'Hidden' ? null : value.deviceType,
      targetSystem: plan.targetSystem === 'Hidden' ? null : value.targetSystem.trim() || null,
    };

    this.submitting.set(true);
    this.formError.set(null);

    this.requestsService
      .create(payload)
      .pipe(finalize(() => this.submitting.set(false)))
      .subscribe({
        next: (created) => void this.router.navigate(['/requests', created.id]),
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          const unmatched = applyServerErrors(this.form, problem);
          this.formError.set(unmatched[0] ?? problem.detail ?? 'The request could not be saved.');
        },
      });
  }

  private onSubCategoryChange(id: number | null): void {
    const subCategory = this.subCategories().find((item) => item.id === id) ?? null;
    this.selected.set(subCategory);

    const plan = planFields(subCategory);
    this.applyRule(this.form.controls.assetTag, plan.assetTag, [Validators.pattern(ASSET_TAG_PATTERN)]);
    this.applyRule(this.form.controls.deviceType, plan.deviceType, []);
    this.applyRule(this.form.controls.targetSystem, plan.targetSystem, [Validators.maxLength(100)]);
  }

  private applyRule(control: AbstractControl, rule: FieldRule, extra: ValidatorFn[]): void {
    control.setValidators(rule === 'Required' ? [Validators.required, ...extra] : extra);
    if (rule === 'Hidden') {
      control.reset();
    }

    control.updateValueAndValidity();
  }
}
