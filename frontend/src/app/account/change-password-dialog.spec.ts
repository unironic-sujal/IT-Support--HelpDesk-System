import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { AuthService } from '../core/auth/auth.service';
import { Notifier } from '../core/ui/notifier';
import { ChangePasswordDialog } from './change-password-dialog';

const find = (root: ParentNode, id: string) =>
  root.querySelector<HTMLElement>(`[data-testid="${id}"]`);

function type(root: ParentNode, id: string, value: string) {
  const input = find(root, id) as HTMLInputElement;
  input.value = value;
  input.dispatchEvent(new Event('input'));
}

function setup() {
  const notifier = { success: vi.fn() };
  const changePassword = vi.fn(() =>
    of({ id: 3, email: 'ravi@helpdesk.local', fullName: 'Ravi', role: 'Requester' as const }),
  );
  TestBed.configureTestingModule({
    imports: [ChangePasswordDialog],
    providers: [
      { provide: AuthService, useValue: { changePassword } },
      { provide: Notifier, useValue: notifier },
    ],
  });

  const fixture = TestBed.createComponent(ChangePasswordDialog);
  const closed = vi.fn();
  fixture.componentInstance.closed.subscribe(closed);
  fixture.detectChanges();
  return {
    fixture,
    element: fixture.nativeElement as HTMLElement,
    notifier,
    closed,
    changePassword,
  };
}

describe('ChangePasswordDialog', () => {
  it('opens with the form and can be cancelled, closed or left with Escape', () => {
    const { element, closed } = setup();
    expect(find(element, 'change-password-title-text')?.textContent).toContain('Change password');
    expect(find(element, 'password-change-form')).not.toBeNull();

    find(element, 'password-change-cancel-btn')!.click();
    find(element, 'change-password-close-btn')!.click();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));

    expect(closed).toHaveBeenCalledTimes(3);
  });

  it('says the password was changed and closes', async () => {
    const { fixture, element, notifier, closed, changePassword } = setup();

    type(element, 'password-change-current-input', 'Mine_Pass_2@');
    type(element, 'password-change-new-input', 'Other_Pass_3#');
    type(element, 'password-change-confirm-input', 'Other_Pass_3#');
    fixture.detectChanges();
    find(element, 'password-change-submit-btn')!.click();
    await fixture.whenStable();

    expect(changePassword).toHaveBeenCalledWith({
      currentPassword: 'Mine_Pass_2@',
      newPassword: 'Other_Pass_3#',
    });
    expect(notifier.success).toHaveBeenCalledWith('Your password was changed.');
    expect(closed).toHaveBeenCalled();
  });
});
