import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { AuthUser } from '../core/auth/auth.models';
import { AuthService } from '../core/auth/auth.service';
import { PasswordChangeForm } from './password-change-form';

const ravi: AuthUser = {
  id: 3,
  email: 'ravi@helpdesk.local',
  fullName: 'Ravi',
  role: 'Requester',
  mustChangePassword: false,
};

const find = (root: ParentNode, id: string) =>
  root.querySelector<HTMLElement>(`[data-testid="${id}"]`);
const text = (root: ParentNode, id: string) =>
  find(root, id)?.textContent?.replace(/\s+/g, ' ').trim();

function type(root: ParentNode, id: string, value: string) {
  const input = find(root, id) as HTMLInputElement;
  input.value = value;
  input.dispatchEvent(new Event('input'));
  input.dispatchEvent(new Event('blur'));
}

function setup(
  options: { mode?: 'first' | 'change'; cancellable?: boolean; result?: unknown } = {},
) {
  const changePassword = vi.fn(() => options.result ?? of(ravi));
  TestBed.configureTestingModule({
    imports: [PasswordChangeForm],
    providers: [{ provide: AuthService, useValue: { changePassword } }],
  });

  const fixture = TestBed.createComponent(PasswordChangeForm);
  fixture.componentRef.setInput('mode', options.mode ?? 'change');
  fixture.componentRef.setInput('cancellable', options.cancellable ?? false);
  const changed = vi.fn();
  const cancelled = vi.fn();
  fixture.componentInstance.changed.subscribe(changed);
  fixture.componentInstance.cancelled.subscribe(cancelled);
  fixture.detectChanges();

  const element = fixture.nativeElement as HTMLElement;
  const fill = (current: string, next: string, again: string) => {
    type(element, 'password-change-current-input', current);
    type(element, 'password-change-new-input', next);
    type(element, 'password-change-confirm-input', again);
    fixture.detectChanges();
  };
  const submit = async () => {
    find(element, 'password-change-submit-btn')!.click();
    await fixture.whenStable();
    fixture.detectChanges();
  };

  return { fixture, element, changePassword, changed, cancelled, fill, submit };
}

describe('PasswordChangeForm', () => {
  it('asks for the password the person was given at the first sign-in, and for the current one later', () => {
    const first = setup({ mode: 'first' });
    expect(first.element.textContent).toContain('Password you were given');
    expect(text(first.element, 'password-change-submit-btn')).toContain(
      'Set password and continue',
    );
    expect(find(first.element, 'password-change-cancel-btn')).toBeNull();
    TestBed.resetTestingModule();

    const later = setup({ mode: 'change', cancellable: true });
    expect(later.element.textContent).toContain('Current password');
    expect(text(later.element, 'password-change-submit-btn')).toContain('Change password');
    find(later.element, 'password-change-cancel-btn')!.click();
    expect(later.cancelled).toHaveBeenCalled();
  });

  it('ticks off the password rule as the new password is typed', () => {
    const { fixture, element } = setup();
    const met = () =>
      element.querySelectorAll('[data-testid="password-change-rule"] li.text-success').length;
    expect(met()).toBe(0);

    type(element, 'password-change-new-input', 'abc');
    fixture.detectChanges();
    expect(met()).toBe(1);

    type(element, 'password-change-new-input', 'Fresh_Pass_2@');
    fixture.detectChanges();
    expect(met()).toBe(5);
  });

  it('says what is missing and sends nothing when the form is empty', async () => {
    const { element, changePassword, submit } = setup();

    await submit();

    expect(element.textContent).toContain('Current password is required.');
    expect(element.textContent).toContain('New password is required.');
    expect(element.textContent).toContain('Repeating the password is required.');
    expect(changePassword).not.toHaveBeenCalled();
  });

  it('refuses a weak password, a different repeat and the same password as before', async () => {
    const { fixture, element, changePassword, fill, submit } = setup();

    fill('First_Pass_1!', 'weakpass', 'weakpass');
    await submit();
    expect(element.textContent).toContain('Password needs an upper case letter.');

    fill('First_Pass_1!', 'Fresh_Pass_2@', 'Fresh_Pass_3@');
    fixture.detectChanges();
    expect(element.textContent).toContain('The two passwords do not match.');

    fill('First_Pass_1!', 'First_Pass_1!', 'First_Pass_1!');
    expect(element.textContent).toContain(
      'Choose a password that is different from your current one.',
    );

    await submit();
    expect(changePassword).not.toHaveBeenCalled();
  });

  it('sends the current and the new password, and says so when it is done', async () => {
    const { element, changePassword, changed, fill, submit } = setup();

    fill('First_Pass_1!', 'Fresh_Pass_2@', 'Fresh_Pass_2@');
    await submit();

    expect(changePassword).toHaveBeenCalledWith({
      currentPassword: 'First_Pass_1!',
      newPassword: 'Fresh_Pass_2@',
    });
    expect(changed).toHaveBeenCalledWith(ravi);
    expect(find(element, 'password-change-error-text')).toBeNull();
  });

  it('shows the answer for a wrong current password under that field', async () => {
    const wrong = throwError(
      () =>
        new HttpErrorResponse({
          status: 400,
          error: {
            status: 400,
            title: 'Validation failed',
            errors: { currentPassword: ['The current password is not correct.'] },
          },
        }),
    );
    const { element, changed, fill, submit } = setup({ result: wrong });

    fill('Wrong_Pass_9!', 'Fresh_Pass_2@', 'Fresh_Pass_2@');
    await submit();

    expect(element.textContent).toContain('The current password is not correct.');
    expect(find(element, 'password-change-error-text')).toBeNull();
    expect(changed).not.toHaveBeenCalled();
  });

  it('shows a locked account above the form', async () => {
    const locked = throwError(
      () =>
        new HttpErrorResponse({
          status: 403,
          error: {
            status: 403,
            title: 'Forbidden',
            detail:
              'Your account is locked. Try again in about 15 minute(s) or ask an Admin to unlock it.',
          },
        }),
    );
    const { element, fill, submit } = setup({ result: locked });

    fill('First_Pass_1!', 'Fresh_Pass_2@', 'Fresh_Pass_2@');
    await submit();

    expect(text(element, 'password-change-error-text')).toContain('Your account is locked.');
  });

  it('shows and hides what is typed in all three fields', () => {
    const { fixture, element } = setup();
    const types = () =>
      ['current', 'new', 'confirm'].map(
        (name) => (find(element, `password-change-${name}-input`) as HTMLInputElement).type,
      );
    expect(types()).toEqual(['password', 'password', 'password']);

    find(element, 'password-change-toggle-btn')!.click();
    fixture.detectChanges();
    expect(types()).toEqual(['text', 'text', 'text']);
  });
});
