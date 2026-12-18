import { Location } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, provideRouter } from '@angular/router';
import { Observable, of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { AuthService } from '../core/auth/auth.service';
import { Notifier } from '../core/ui/notifier';
import { ResetPasswordPage, resetTokenFrom } from './reset-password-page';

const TOKEN = 'abcDEF0123456789_-abcDEF0123456789_-abc';
const fresh = 'Fresh_Pass_2@';

const find = (root: ParentNode, id: string) =>
  root.querySelector<HTMLElement>(`[data-testid="${id}"]`);

function type(root: ParentNode, id: string, value: string) {
  const input = find(root, id) as HTMLInputElement;
  input.value = value;
  input.dispatchEvent(new Event('input'));
}

function refusal(status: number, body: object): () => Observable<void> {
  return () => throwError(() => new HttpErrorResponse({ status, error: { status, ...body } }));
}

function setup(
  fragment: string | null = `token=${TOKEN}`,
  call: () => Observable<void> = () => of(undefined),
) {
  const auth = { resetPassword: vi.fn(call) };
  const notifier = { success: vi.fn() };
  const location = { replaceState: vi.fn() };
  TestBed.configureTestingModule({
    imports: [ResetPasswordPage],
    providers: [
      provideRouter([]),
      { provide: AuthService, useValue: auth },
      { provide: Notifier, useValue: notifier },
      { provide: Location, useValue: location },
      { provide: ActivatedRoute, useValue: { snapshot: { fragment } } },
    ],
  });

  const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
  const fixture = TestBed.createComponent(ResetPasswordPage);
  fixture.detectChanges();
  return {
    fixture,
    element: fixture.nativeElement as HTMLElement,
    auth,
    notifier,
    location,
    navigate,
  };
}

async function choose(
  fixture: { detectChanges(): void; whenStable(): Promise<unknown> },
  element: HTMLElement,
  password = fresh,
  repeat = password,
) {
  type(element, 'reset-password-new-input', password);
  type(element, 'reset-password-confirm-input', repeat);
  fixture.detectChanges();
  find(element, 'reset-password-submit-btn')!.click();
  await fixture.whenStable();
  fixture.detectChanges();
}

describe('resetTokenFrom', () => {
  it('reads the token from the part of the address after the #', () => {
    expect(resetTokenFrom(`token=${TOKEN}`)).toBe(TOKEN);
    expect(resetTokenFrom(`x=1&token=${TOKEN}`)).toBe(TOKEN);
  });

  it.each([
    null,
    undefined,
    '',
    'x=1',
    'token=',
    'token=has space',
    'token=with/slash',
    `token=${'a'.repeat(129)}`,
  ])('finds no token in %j', (fragment) => {
    expect(resetTokenFrom(fragment)).toBeNull();
  });
});

describe('ResetPasswordPage', () => {
  it('shows the form for a link with a token, and takes the token out of the address bar', () => {
    const { element, location } = setup();

    expect(find(element, 'reset-password-title-text')?.textContent).toContain(
      'Choose a new password',
    );
    expect(find(element, 'reset-password-form')).not.toBeNull();
    expect(find(element, 'reset-password-link-problem')).toBeNull();
    expect(location.replaceState).toHaveBeenCalledWith('/reset-password');
    expect(JSON.stringify(location.replaceState.mock.calls)).not.toContain(TOKEN);
  });

  it('explains that a link without a token cannot be used, and offers a new one', () => {
    const { element, location } = setup(null);

    expect(find(element, 'reset-password-link-problem-text')?.textContent).toContain(
      'This link is not complete.',
    );
    expect(find(element, 'reset-password-form')).toBeNull();
    expect(find(element, 'reset-password-new-link-btn')?.getAttribute('href')).toBe(
      '/forgot-password',
    );
    expect(find(element, 'reset-password-back-link')?.getAttribute('href')).toBe('/login');
    expect(location.replaceState).not.toHaveBeenCalled();
  });

  it('treats a token with odd characters like no token', () => {
    const { element, auth } = setup('token=<script>');

    expect(find(element, 'reset-password-link-problem')).not.toBeNull();
    expect(auth.resetPassword).not.toHaveBeenCalled();
  });

  it('ticks the parts of the rule as the password is typed', () => {
    const { fixture, element } = setup();
    const met = () =>
      element.querySelectorAll('[data-testid="reset-password-rule"] .text-success').length;
    expect(met()).toBe(0);

    type(element, 'reset-password-new-input', 'abc');
    fixture.detectChanges();
    expect(met()).toBe(1);

    type(element, 'reset-password-new-input', fresh);
    fixture.detectChanges();
    expect(met()).toBe(5);
  });

  it('does not send a password the rule refuses or two that differ, and says why', async () => {
    const { fixture, element, auth } = setup();

    await choose(fixture, element, 'short');
    expect(element.textContent).toContain('Password must be at least 8 characters.');

    await choose(fixture, element, fresh, 'Another_Pass_3#');
    expect(element.textContent).toContain('The two passwords do not match.');
    expect(auth.resetPassword).not.toHaveBeenCalled();
  });

  it('shows and hides what was typed', () => {
    const { fixture, element } = setup();
    const kind = (id: string) => (find(element, id) as HTMLInputElement).type;
    expect([kind('reset-password-new-input'), kind('reset-password-confirm-input')]).toEqual([
      'password',
      'password',
    ]);

    find(element, 'reset-password-toggle-btn')!.click();
    fixture.detectChanges();

    expect([kind('reset-password-new-input'), kind('reset-password-confirm-input')]).toEqual([
      'text',
      'text',
    ]);
  });

  it('sends the token with the new password, then says so and goes to sign in', async () => {
    const { fixture, element, auth, notifier, navigate } = setup();

    await choose(fixture, element);

    expect(auth.resetPassword).toHaveBeenCalledWith(TOKEN, fresh);
    expect(notifier.success).toHaveBeenCalledWith('Your password was changed. Sign in with it.');
    expect(navigate).toHaveBeenCalledWith('/login');
  });

  it('replaces the form with the reason when the link has run out or was used', async () => {
    const message = 'This link has expired or has already been used. Ask for a new one.';
    const { fixture, element, navigate } = setup(
      `token=${TOKEN}`,
      refusal(400, { errors: { token: [message] } }),
    );

    await choose(fixture, element);

    expect(find(element, 'reset-password-link-problem-text')?.textContent).toContain(message);
    expect(find(element, 'reset-password-form')).toBeNull();
    expect(find(element, 'reset-password-new-link-btn')).not.toBeNull();
    expect(navigate).not.toHaveBeenCalled();
  });

  it("keeps the form and shows the API's message when it refuses the password", async () => {
    const { fixture, element, notifier } = setup(
      `token=${TOKEN}`,
      refusal(400, { errors: { newPassword: ['Password needs a symbol.'] } }),
    );

    await choose(fixture, element);

    expect(element.textContent).toContain('Password needs a symbol.');
    expect(find(element, 'reset-password-form')).not.toBeNull();
    expect(find(element, 'reset-password-link-problem')).toBeNull();
    expect(notifier.success).not.toHaveBeenCalled();
  });

  it('keeps the form and shows the refusal when too many tries were made', async () => {
    const { fixture, element, navigate } = setup(
      `token=${TOKEN}`,
      refusal(429, { detail: 'Too many attempts. Wait a minute and try again.' }),
    );

    await choose(fixture, element);

    expect(find(element, 'reset-password-error-text')?.textContent).toContain(
      'Too many attempts. Wait a minute and try again.',
    );
    expect(find(element, 'reset-password-form')).not.toBeNull();
    expect(navigate).not.toHaveBeenCalled();
  });
});
