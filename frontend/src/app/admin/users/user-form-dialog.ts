import { A11yModule } from '@angular/cdk/a11y';
import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { finalize, startWith } from 'rxjs';
import { toApiProblem } from '../../core/api/api-problem';
import { applyServerErrors } from '../../core/api/apply-server-errors';
import { AuditEntry, USER_ROLES, UserOption, UserRecord, UserRole } from '../../core/api/users.models';
import { UsersService } from '../../core/api/users.service';
import { visibleError } from '../../core/forms/error-text';
import { generatePassword, passwordChecklist, passwordRule } from '../../core/forms/password-rule';
import { Field } from '../../shared/ui/field';
import { Icon } from '../../shared/ui/icon';

const ACTION_LABELS: Record<string, string> = {
  UserCreated: 'Account created',
  UserUpdated: 'Details changed',
  UserDeactivated: 'Account deactivated',
  UserReactivated: 'Account reactivated',
  UserUnlocked: 'Account unlocked',
  PasswordSet: 'Temporary password set',
};

/** Creates a user, or edits one (US-2.1, US-2.2). The role, manager, department and active status are all here. */
@Component({
  selector: 'app-user-form-dialog',
  imports: [A11yModule, DatePipe, Field, Icon, ReactiveFormsModule],
  template: `
    <div class="fixed inset-0 z-50 flex items-center justify-center bg-inverse-surface/40 p-gutter-md" data-testid="user-form-backdrop">
      <div
        class="card flex max-h-[92vh] w-full max-w-xl flex-col overflow-hidden"
        role="dialog"
        aria-modal="true"
        aria-labelledby="user-form-title"
        cdkTrapFocus
        [cdkTrapFocusAutoCapture]="true"
        data-testid="user-form-dialog"
      >
        <header class="flex items-center justify-between border-b border-outline-variant px-gutter-lg py-gutter-md">
          <h2 id="user-form-title" class="font-title text-title-lg text-on-surface" data-testid="user-form-title-text">{{ user() ? 'Edit user' : 'Create user' }}</h2>
          <button type="button" class="btn-ghost" (click)="close()" aria-label="Close" data-testid="user-form-close-btn"><app-icon name="close" [size]="20" /></button>
        </header>

        <form class="flex flex-col gap-gutter-md overflow-y-auto p-gutter-lg" [formGroup]="form" (ngSubmit)="submit()" novalidate>
          @if (formError(); as message) {
            <div role="alert" class="flex items-start gap-gutter-sm rounded-md border border-error/30 bg-error-container p-gutter-md text-on-error-container">
              <app-icon name="error" [size]="20" />
              <p class="font-body text-body-md" data-testid="user-form-error-text">{{ message }}</p>
            </div>
          }

          <app-field label="Full name" [error]="visibleError(form.controls.fullName, 'Full name')">
            <input class="field-control" formControlName="fullName" autocomplete="off" maxlength="100" data-testid="user-form-fullname-input" />
          </app-field>

          <app-field label="Email" [error]="visibleError(form.controls.email, 'Email')">
            <input class="field-control" type="email" formControlName="email" autocomplete="off" maxlength="256" data-testid="user-form-email-input" />
          </app-field>

          <div class="grid grid-cols-1 gap-gutter-md sm:grid-cols-2">
            <app-field label="Role" [error]="visibleError(form.controls.role, 'Role')" [hint]="isSelf() ? 'You cannot change your own role.' : null">
              <select class="field-control" formControlName="role" data-testid="user-form-role-select">
                @for (role of roles; track role) {
                  <option [value]="role">{{ role }}</option>
                }
              </select>
            </app-field>

            <app-field label="Department" requirement="optional" [error]="visibleError(form.controls.department, 'Department')">
              <input class="field-control" formControlName="department" autocomplete="off" maxlength="100" data-testid="user-form-department-input" />
            </app-field>
          </div>

          <app-field
            label="Reporting manager"
            requirement="optional"
            [error]="visibleError(form.controls.reportingManagerId, 'Reporting manager')"
            hint="Approvals for this person's requests go to their manager. With no manager, an Admin approves."
          >
            <select class="field-control" formControlName="reportingManagerId" data-testid="user-form-manager-select">
              <option [ngValue]="null">No reporting manager</option>
              @for (manager of managerChoices(); track manager.id) {
                <option [ngValue]="manager.id">{{ manager.fullName }} ({{ manager.role }})</option>
              }
            </select>
          </app-field>

          @if (!user()) {
            <app-field label="First password" [error]="visibleError(form.controls.password, 'Password')">
              <div class="flex gap-gutter-sm">
                <input
                  class="field-control"
                  [type]="showPassword() ? 'text' : 'password'"
                  formControlName="password"
                  autocomplete="new-password"
                  maxlength="128"
                  data-testid="user-form-password-input"
                />
                <button type="button" class="btn-secondary shrink-0" (click)="generate()" data-testid="user-form-generate-btn"><app-icon name="key" [size]="18" />Generate</button>
                <button
                  type="button"
                  class="btn-ghost shrink-0"
                  (click)="showPassword.set(!showPassword())"
                  [attr.aria-label]="showPassword() ? 'Hide password' : 'Show password'"
                  data-testid="user-form-password-toggle-btn"
                >
                  <app-icon [name]="showPassword() ? 'visibility_off' : 'visibility'" [size]="20" />
                </button>
              </div>
            </app-field>
            <ul class="grid grid-cols-1 gap-x-gutter-md gap-y-1 sm:grid-cols-2" aria-label="Password rule" data-testid="user-form-password-rule">
              @for (item of checklist(); track item.label) {
                <li class="flex items-center gap-gutter-xs font-body text-body-sm" [class]="item.met ? 'text-success' : 'text-on-surface-variant'">
                  <app-icon [name]="item.met ? 'check_circle' : 'schedule'" [size]="16" />
                  {{ item.label }}
                </li>
              }
            </ul>
            <p class="font-body text-body-sm text-on-surface-variant">The password is shown only now. Share it with the person safely; it is never displayed again.</p>
          }

          <label class="flex items-start gap-gutter-sm">
            <input type="checkbox" class="mt-1 rounded-[4px] border-outline-variant text-primary focus:ring-primary" formControlName="isActive" data-testid="user-form-active-checkbox" />
            <span class="flex flex-col">
              <span class="font-label text-label-lg text-on-surface">Active</span>
              <span class="font-body text-body-sm text-on-surface-variant">
                @if (isSelf()) {
                  You cannot deactivate your own account.
                } @else {
                  An inactive person cannot sign in. Their requests, comments and history stay.
                }
              </span>
            </span>
          </label>

          @if (user(); as existing) {
            <section aria-label="Recent activity" class="flex flex-col gap-gutter-xs border-t border-outline-variant pt-gutter-md">
              <h3 class="font-label text-label-lg text-on-surface">Recent activity</h3>
              @if (audit().length === 0) {
                <p class="font-body text-body-sm text-on-surface-variant" data-testid="user-form-audit-empty-text">Nothing has been done to this account yet.</p>
              } @else {
                <ul class="flex flex-col gap-1">
                  @for (entry of audit(); track entry.id) {
                    <li class="font-body text-body-sm text-on-surface-variant" data-testid="user-form-audit-row">
                      <span class="text-on-surface">{{ label(entry) }}</span>
                      by {{ entry.actorName ?? 'the system' }}, {{ entry.createdAt | date: 'd MMM y, HH:mm' }}@if (entry.detail) {
                        <span> · {{ entry.detail }}</span>
                      }
                    </li>
                  }
                </ul>
              }
              <button type="button" class="btn-ghost -ml-gutter-sm self-start" (click)="passwordRequested.emit(existing)" data-testid="user-form-set-password-btn">
                <app-icon name="key" [size]="18" />
                Set a temporary password
              </button>
            </section>
          }

          <div class="flex flex-wrap justify-end gap-gutter-sm">
            <button type="button" class="btn-ghost" (click)="close()" [disabled]="saving()" data-testid="user-form-cancel-btn">Cancel</button>
            <button type="submit" class="btn-primary" [disabled]="saving()" data-testid="user-form-submit-btn">
              <app-icon [name]="user() ? 'save' : 'person_add'" [size]="18" />
              {{ saving() ? 'Saving…' : user() ? 'Save changes' : 'Create user' }}
            </button>
          </div>
        </form>
      </div>
    </div>
  `,
  host: { '(document:keydown.escape)': 'close()' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UserFormDialog implements OnInit {
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly usersService = inject(UsersService);
  private readonly destroyRef = inject(DestroyRef);

  /** The person being edited. Empty means a new user. */
  readonly user = input<UserRecord | null>(null);
  readonly managers = input.required<UserOption[]>();
  /** The Admin using the screen, who may not deactivate or demote themselves. */
  readonly currentUserId = input.required<number>();

  readonly saved = output<UserRecord>();
  readonly closed = output<void>();
  readonly passwordRequested = output<UserRecord>();

  protected readonly roles = USER_ROLES;
  protected readonly visibleError = visibleError;
  protected readonly saving = signal(false);
  protected readonly formError = signal<string | null>(null);
  protected readonly showPassword = signal(false);
  protected readonly audit = signal<AuditEntry[]>([]);

  protected readonly form = this.formBuilder.group({
    fullName: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(100)]],
    email: ['', [Validators.required, Validators.email, Validators.maxLength(256)]],
    role: this.formBuilder.control<UserRole>('Requester', Validators.required),
    department: ['', Validators.maxLength(100)],
    reportingManagerId: this.formBuilder.control<number | null>(null),
    password: [''],
    isActive: [true],
  });

  private readonly passwordText = toSignal(this.form.controls.password.valueChanges.pipe(startWith('')), { initialValue: '' });
  protected readonly checklist = computed(() => passwordChecklist(this.passwordText()));
  protected readonly isSelf = computed(() => this.user()?.id === this.currentUserId());

  /** Everyone who can be picked, without the person being edited, and with a manager who is no longer active so a save keeps them. */
  protected readonly managerChoices = computed(() => {
    const existing = this.user();
    const choices = this.managers().filter((option) => option.id !== existing?.id);
    if (existing?.reportingManagerId && !choices.some((option) => option.id === existing.reportingManagerId)) {
      choices.push({ id: existing.reportingManagerId, fullName: `${existing.reportingManagerName ?? 'Former manager'} (inactive)`, email: '', role: 'Requester' });
    }

    return choices;
  });

  ngOnInit(): void {
    const existing = this.user();
    if (existing) {
      this.form.patchValue({
        fullName: existing.fullName,
        email: existing.email,
        role: existing.role,
        department: existing.department ?? '',
        reportingManagerId: existing.reportingManagerId,
        isActive: existing.isActive,
      });
      if (this.isSelf()) {
        this.form.controls.role.disable();
        this.form.controls.isActive.disable();
      }

      this.usersService.audit(existing.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: (items) => this.audit.set(items), error: () => undefined });
    } else {
      this.form.controls.password.addValidators([Validators.required, passwordRule]);
    }
  }

  protected label(entry: AuditEntry): string {
    return ACTION_LABELS[entry.action] ?? entry.action;
  }

  protected generate(): void {
    this.form.controls.password.setValue(generatePassword());
    this.form.controls.password.markAsTouched();
    this.showPassword.set(true);
  }

  protected close(): void {
    if (!this.saving()) {
      this.closed.emit();
    }
  }

  protected submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    const existing = this.user();
    const common = {
      fullName: value.fullName.trim(),
      email: value.email.trim(),
      role: value.role,
      department: value.department.trim() || null,
      reportingManagerId: value.reportingManagerId,
      isActive: value.isActive,
    };

    this.saving.set(true);
    this.formError.set(null);
    const request = existing
      ? this.usersService.update(existing.id, common)
      : this.usersService.create({ ...common, password: value.password });

    request.pipe(finalize(() => this.saving.set(false))).subscribe({
      next: (saved) => this.saved.emit(saved),
      error: (error: unknown) => {
        const problem = toApiProblem(error);
        const unmatched = applyServerErrors(this.form, problem);
        const hasFieldErrors = Object.keys(problem.errors ?? {}).length > unmatched.length;
        this.formError.set(unmatched[0] ?? (hasFieldErrors ? null : (problem.detail ?? 'The user could not be saved.')));
      },
    });
  }
}
