import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { AbstractControl, NonNullableFormBuilder, ReactiveFormsModule, ValidatorFn, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { Router, RouterLink } from '@angular/router';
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
import { errorText } from '../core/forms/error-text';
import { PriorityBadge } from '../shared/badges/priority-badge';
import { ASSET_TAG_PATTERN, planFields } from './new-request-rules';

@Component({
  selector: 'app-new-request-page',
  imports: [
    MatButtonModule,
    MatCardModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    PriorityBadge,
    ReactiveFormsModule,
    RouterLink,
  ],
  templateUrl: './new-request-page.html',
  styleUrl: './new-request-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NewRequestPage {
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly catalog = inject(CatalogService);
  private readonly requestsService = inject(RequestsService);
  private readonly router = inject(Router);

  protected readonly errorText = errorText;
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
    this.catalog.getSubCategories().subscribe({
      next: (items) => this.subCategories.set(items),
      error: (error: unknown) =>
        this.loadError.set(toApiProblem(error).detail ?? 'The sub-categories could not be loaded.'),
    });
  }

  protected onSubCategoryChange(id: number): void {
    const subCategory = this.subCategories().find((item) => item.id === id) ?? null;
    this.selected.set(subCategory);

    const plan = planFields(subCategory);
    this.applyRule(this.form.controls.assetTag, plan.assetTag, [Validators.pattern(ASSET_TAG_PATTERN)]);
    this.applyRule(this.form.controls.deviceType, plan.deviceType, []);
    this.applyRule(this.form.controls.targetSystem, plan.targetSystem, [Validators.maxLength(100)]);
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

  private applyRule(control: AbstractControl, rule: FieldRule, extra: ValidatorFn[]): void {
    control.setValidators(rule === 'Required' ? [Validators.required, ...extra] : extra);
    if (rule === 'Hidden') {
      control.reset();
    }

    control.updateValueAndValidity();
  }
}