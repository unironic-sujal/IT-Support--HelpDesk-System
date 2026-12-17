import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { AuthUser } from '../core/auth/auth.models';
import { AuthService } from '../core/auth/auth.service';
import { Notifier } from '../core/ui/notifier';
import { SetPasswordPage } from './set-password-page';

const ravi: AuthUser = {
  id: 3,
  email: 'ravi@helpdesk.local',
  fullName: 'Ravi',
  role: 'Requester',
  mustChangePassword: true,
};
const chosen: AuthUser = { ...ravi, mustChangePassword: false };

const find = (root: ParentNode, id: string) =>
  root.querySelector<HTMLElement>(`[data-testid="${id}"]`);

function type(root: ParentNode, id: string, value: string) {
  const input = find(root, id) as HTMLInputElement;
  input.value = value;
  input.dispatchEvent(new Event('input'));
}

function setup(returnUrl: string | null = null) {
  const auth = {
    user: () => ravi,
    landingPath: () => '/my-requests',
    logout: vi.fn(),
    changePassword: vi.fn(() => of(chosen)),
  };
  const notifier = { success: vi.fn() };
  TestBed.configureTestingModule({
    imports: [SetPasswordPage],
    providers: [
      provideRouter([]),
      { provide: AuthService, useValue: auth },
      { provide: Notifier, useValue: notifier },
      {
        provide: ActivatedRoute,
        useValue: {
          snapshot: { queryParamMap: convertToParamMap(returnUrl ? { returnUrl } : {}) },
        },
      },
    ],
  });

  const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
  const fixture = TestBed.createComponent(SetPasswordPage);
  fixture.detectChanges();
  return { fixture, element: fixture.nativeElement as HTMLElement, auth, notifier, navigate };
}

async function choose(
  fixture: { detectChanges(): void; whenStable(): Promise<unknown> },
  element: HTMLElement,
) {
  type(element, 'password-change-current-input', 'First_Pass_1!');
  type(element, 'password-change-new-input', 'Fresh_Pass_2@');
  type(element, 'password-change-confirm-input', 'Fresh_Pass_2@');
  fixture.detectChanges();
  find(element, 'password-change-submit-btn')!.click();
  await fixture.whenStable();
  fixture.detectChanges();
}

describe('SetPasswordPage', () => {
  it('explains that an Admin chose the password, shows who is signed in and has no way to skip', () => {
    const { element } = setup();

    expect(find(element, 'set-password-title-text')?.textContent).toContain('Set a new password');
    expect(find(element, 'set-password-intro-text')?.textContent).toContain(
      'chosen for you by an Admin',
    );
    expect(element.textContent).toContain('ravi@helpdesk.local');
    expect(find(element, 'password-change-form')).not.toBeNull();
    expect(find(element, 'password-change-cancel-btn')).toBeNull();
  });

  it('goes to the page the person was heading for once the password is set', async () => {
    const { fixture, element, notifier, navigate } = setup('/requests/12');

    await choose(fixture, element);

    expect(notifier.success).toHaveBeenCalledWith('Your password is set.');
    expect(navigate).toHaveBeenCalledWith('/requests/12');
  });

  it('goes to the landing page of the role when no page was remembered, or one that is not in this app', async () => {
    const plain = setup();
    await choose(plain.fixture, plain.element);
    expect(plain.navigate).toHaveBeenCalledWith('/my-requests');
    TestBed.resetTestingModule();

    const odd = setup('https://evil.example');
    await choose(odd.fixture, odd.element);
    expect(odd.navigate).toHaveBeenCalledWith('/my-requests');
  });

  it('signs out when the person chooses to', () => {
    const { element, auth } = setup();

    find(element, 'set-password-signout-btn')!.click();

    expect(auth.logout).toHaveBeenCalled();
  });
});
