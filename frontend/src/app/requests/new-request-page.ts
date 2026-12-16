import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { AbstractControl, NonNullableFormBuilder, ReactiveFormsModule, ValidatorFn, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Subject, finalize, startWith, takeUntil } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { applyServerErrors } from '../core/api/apply-server-errors';
import { AiService } from '../core/api/ai.service';
import { CatalogService } from '../core/api/catalog.service';
import {
  CategoryInfo,
  CreateRequestPayload,
  DEVICE_TYPES,
  DeviceType,
  FieldRule,
  ReasonCheck,
  SubCategory,
} from '../core/api/requests.models';
import { RequestsService } from '../core/api/requests.service';
import { AttachmentsService } from '../core/api/attachments.service';
import { Notifier } from '../core/ui/notifier';
import { visibleError } from '../core/forms/error-text';
import { formatSlaTarget } from '../core/format/duration';
import { PriorityBadge } from '../shared/badges/priority-badge';
import { Field } from '../shared/ui/field';
import { Icon } from '../shared/ui/icon';
import { PageHeader } from '../shared/ui/page-header';
import { Now } from '../core/time/now';
import { IntakeChat, IntakeHandover } from './intake/intake-chat';
import { AttachmentPicker } from './attachments/attachment-picker';
import { ASSET_TAG_PATTERN, VPN_MAX_MONTHS, VPN_MONTH_CHOICES, draftFormValues, planFields, todayUtc, vpnEndDate } from './new-request-rules';

/** How the Requester is raising the request: by chatting to the assistant or by filling in the form. */
export type RaiseMode = 'chat' | 'form';

@Component({
  selector: 'app-new-request-page',
  imports: [AttachmentPicker, DatePipe, Field, Icon, IntakeChat, PageHeader, PriorityBadge, ReactiveFormsModule, RouterLink],
  templateUrl: './new-request-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NewRequestPage {
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly catalog = inject(CatalogService);
  private readonly ai = inject(AiService);
  private readonly requestsService = inject(RequestsService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  private readonly now = inject(Now);
  private readonly attachmentsService = inject(AttachmentsService);
  private readonly notifier = inject(Notifier);

  protected readonly visibleError = visibleError;
  protected readonly formatSlaTarget = formatSlaTarget;
  protected readonly deviceTypes = DEVICE_TYPES;
  protected readonly vpnMonthChoices = VPN_MONTH_CHOICES;
  protected readonly vpnMaxMonths = VPN_MAX_MONTHS;
  protected readonly subCategories = signal<SubCategory[]>([]);
  protected readonly category = signal<CategoryInfo>({ name: 'IT Support', description: '' });
  protected readonly selected = signal<SubCategory | null>(null);
  protected readonly plan = computed(() => planFields(this.selected()));
  protected readonly submitting = signal(false);
  /** Null until the page knows whether the assistant is on, so the page does not show one screen and then swap it. */
  protected readonly mode = signal<RaiseMode | null>(null);
  protected readonly intakeAvailable = signal(false);
  /** True once a chat draft has been put in the form, so the form says where the values came from. */
  protected readonly draftApplied = signal(false);
  private assistantInteractionId: number | null = null;
  /** The advice for the VPN reason. It never blocks the form: the fixed rules above are always checked by the code (US-11.3 AC2). */
  protected readonly reasonCheck = signal<ReasonCheck | null>(null);
  protected readonly checkingReason = signal(false);
  protected readonly reasonCheckNote = signal<string | null>(null);
  private readonly reasonChanged$ = new Subject<void>();
  /** Files that passed the check and are sent once the request exists. */
  protected readonly attachments = signal<File[]>([]);
  protected readonly loadError = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);
  /** The earliest start date the server accepts: today, in UTC. */
  protected readonly minStartDate = computed(() => todayUtc(this.now.value()));

  protected readonly form = this.formBuilder.group({
    subCategoryId: this.formBuilder.control<number | null>(null, Validators.required),
    title: ['', [Validators.required, Validators.minLength(5), Validators.maxLength(150)]],
    description: ['', [Validators.required, Validators.minLength(10), Validators.maxLength(2000)]],
    assetTag: [''],
    deviceType: this.formBuilder.control<DeviceType | null>(null),
    targetSystem: [''],
    vpnStartDate: [''],
    vpnDurationMonths: this.formBuilder.control<number>(VPN_MAX_MONTHS),
    vpnReason: [''],
  });

  private readonly vpnValues = toSignal(this.form.valueChanges.pipe(startWith(null)), { initialValue: null });

  /** The last day of the access, shown while the Requester fills in the dates (start date plus months, minus one day). */
  protected readonly vpnEnd = computed(() => {
    this.vpnValues();
    const { vpnStartDate, vpnDurationMonths } = this.form.getRawValue();
    return vpnStartDate ? vpnEndDate(vpnStartDate, Number(vpnDurationMonths)) : null;
  });

  constructor() {
    this.form.controls.subCategoryId.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((id) => this.onSubCategoryChange(id));

    this.form.controls.vpnReason.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.resetReasonCheck());

    this.chooseStartingMode();

    this.catalog.getCategory().subscribe({ next: (item) => this.category.set(item), error: () => undefined });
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

  /**
   * The chat is where a Requester starts, unless they came with a sub-category already chosen (a link from the trends panel) or asked
   * for the form. A failure to learn whether the assistant is on is not shown: the form always works.
   */
  private chooseStartingMode(): void {
    const query = this.route.snapshot.queryParamMap;
    const wantsForm = query.get('mode') === 'form' || query.has('subCategoryId');
    if (wantsForm) {
      this.mode.set('form');
    }

    this.ai
      .features()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (features) => {
          this.intakeAvailable.set(features.intake);
          this.mode.update((current) => current ?? (features.intake ? 'chat' : 'form'));
        },
        error: () => this.mode.update((current) => current ?? 'form'),
      });
  }

  protected setMode(mode: RaiseMode): void {
    this.mode.set(mode);
  }

  /** The assistant is switched off: stop offering it and show the form. */
  protected onIntakeUnavailable(): void {
    this.intakeAvailable.set(false);
    this.mode.set('form');
  }

  /**
   * Puts a chat draft in the form. The sub-category goes first, because choosing it resets the fields that depend on it; then the
   * values are set and every field is marked as visited, so whatever is still missing shows what is wrong.
   */
  protected useDraft(handover: IntakeHandover): void {
    const { draft, interactionId } = handover;
    if (draft.subCategoryId === null || !this.subCategories().some((item) => item.id === draft.subCategoryId)) {
      return;
    }

    this.form.controls.subCategoryId.setValue(draft.subCategoryId);
    this.form.patchValue(draftFormValues(draft, this.plan()));
    this.form.markAllAsTouched();
    this.assistantInteractionId = interactionId;
    this.draftApplied.set(true);
    this.mode.set('form');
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

  /** "Check my reason": asks the API, which asks the AI. A failure shows nothing and the form submits as usual (US-11.3 AC3). */
  protected checkReason(): void {
    const reason = this.form.controls.vpnReason.value.trim();
    const subCategoryId = this.selected()?.id;
    if (!reason || subCategoryId === undefined || this.checkingReason()) {
      return;
    }

    this.reasonCheck.set(null);
    this.reasonCheckNote.set(null);
    this.checkingReason.set(true);
    this.ai
      .checkReason(reason, subCategoryId)
      .pipe(
        takeUntil(this.reasonChanged$),
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.checkingReason.set(false)),
      )
      .subscribe({
        next: (result) => this.reasonCheck.set(result.available && result.tip ? result : null),
        error: (error: unknown) => {
          if (toApiProblem(error).status === 429) {
            this.reasonCheckNote.set('You have checked many times in a short while. Try again in a minute. You can submit your request as it is.');
          }
        },
      });
  }

  private resetReasonCheck(): void {
    this.reasonChanged$.next();
    this.reasonCheck.set(null);
    this.reasonCheckNote.set(null);
    this.checkingReason.set(false);
  }

  protected counter(value: string, max: number): string {
    return `${value.length} / ${max}`;
  }

  protected submit(): void {
    if (this.form.invalid) {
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
      ...(plan.vpn
        ? {
            vpnStartDate: value.vpnStartDate,
            vpnDurationMonths: Number(value.vpnDurationMonths),
            vpnReason: value.vpnReason.trim(),
          }
        : {}),
      ...(this.assistantInteractionId === null ? {} : { assistantInteractionId: this.assistantInteractionId }),
    };

    this.submitting.set(true);
    this.formError.set(null);

    this.requestsService
      .create(payload)
      .pipe(finalize(() => this.submitting.set(false)))
      .subscribe({
        next: (created) => this.attachThenOpen(created.id),
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          const unmatched = applyServerErrors(this.form, problem);
          this.formError.set(unmatched[0] ?? problem.detail ?? 'The request could not be saved.');
        },
      });
  }

  /**
   * The request exists now. Send the files; if that fails the request is kept, the page says what went wrong, and the
   * request page lets the Requester try again.
   */
  private attachThenOpen(id: number): void {
    const files = this.attachments();
    if (files.length === 0) {
      void this.router.navigate(['/requests', id]);
      return;
    }

    this.submitting.set(true);
    this.attachmentsService
      .upload(id, files)
      .pipe(finalize(() => this.submitting.set(false)))
      .subscribe({
        next: () => void this.router.navigate(['/requests', id]),
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          const reason = problem.errors ? Object.values(problem.errors).flat().join(' ') : (problem.detail ?? 'Something went wrong.');
          this.notifier.error(`The request was saved, but the files were not attached. ${reason} You can add them on the request page.`);
          void this.router.navigate(['/requests', id]);
        },
      });
  }

  private onSubCategoryChange(id: number | null): void {
    const subCategory = this.subCategories().find((item) => item.id === id) ?? null;
    this.selected.set(subCategory);
    this.resetReasonCheck();

    const plan = planFields(subCategory);
    this.applyRule(this.form.controls.assetTag, plan.assetTag, [Validators.pattern(ASSET_TAG_PATTERN)]);
    this.applyRule(this.form.controls.deviceType, plan.deviceType, []);
    this.applyRule(this.form.controls.targetSystem, plan.targetSystem, [Validators.maxLength(100)]);
    this.applyRule(this.form.controls.vpnStartDate, plan.vpn ? 'Required' : 'Hidden', [this.notInThePast()]);
    this.applyRule(this.form.controls.vpnReason, plan.vpn ? 'Required' : 'Hidden', [Validators.minLength(10), Validators.maxLength(500)]);
    this.applyRule(this.form.controls.vpnDurationMonths, plan.vpn ? 'Required' : 'Hidden', [Validators.min(1), Validators.max(VPN_MAX_MONTHS)]);
    if (!plan.vpn) {
      this.form.controls.vpnDurationMonths.setValue(VPN_MAX_MONTHS);
    }
  }

  private notInThePast(): ValidatorFn {
    return (control) => (control.value && control.value < this.minStartDate() ? { past: true } : null);
  }

  private applyRule(control: AbstractControl, rule: FieldRule, extra: ValidatorFn[]): void {
    control.setValidators(rule === 'Required' ? [Validators.required, ...extra] : extra);
    if (rule === 'Hidden') {
      control.reset();
    }

    control.updateValueAndValidity();
  }
}
