import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Observable, of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { AuthService } from '../core/auth/auth.service';
import { ForgotPasswordPage } from './forgot-password-page';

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

function setup(request: () => Observable<void> = () => of(undefined)) {
  const auth = { requestPasswordReset: vi.fn(request) };
  TestBed.configureTestingModule({
    imports: [ForgotPasswordPage],
    providers: [provideRouter([]), { provide: AuthService, useValue: auth }],
  });

  const fixture = TestBed.createComponent(ForgotPasswordPage);
  fixture.detectChanges();
  return { fixture, element: fixture.nativeElement as HTMLElement, auth };
}

async function ask(
  fixture: { detectChanges(): void; whenStable(): Promise<unknown> },
  element: HTMLElement,
  email: string,
) {
  type(element, 'forgot-password-email-input', email);
  fixture.detectChanges();
  find(element, 'forgot-password-submit-btn')!.click();
  await fixture.whenStable();
  fixture.detectChanges();
}

describe('ForgotPasswordPage', () => {
  it('asks for the work email, says what will happen and can go back to sign in', () => {
    const { element } = setup();

    expect(find(element, 'forgot-password-title-text')?.textContent).toContain(
      'Forgot your password?',
    );
    expect(find(element, 'forgot-password-intro-text')?.textContent).toContain(
      'we will send a link',
    );
    expect(find(element, 'forgot-password-email-input')).not.toBeNull();
    expect(find(element, 'forgot-password-sent-text')).toBeNull();
    expect(find(element, 'forgot-password-back-link')?.getAttribute('href')).toBe('/login');
  });

  it('does not send an empty address or one that is not an address, and says why', async () => {
    const { fixture, element, auth } = setup();

    await ask(fixture, element, '');
    expect(element.textContent).toContain('Email is required.');

    await ask(fixture, element, 'not-an-address');
    expect(element.textContent).toContain('Enter a valid email address.');
    expect(auth.requestPasswordReset).not.toHaveBeenCalled();
    expect(find(element, 'forgot-password-sent-text')).toBeNull();
  });

  it('sends the address without stray spaces and then says to check the email, naming the address', async () => {
    const { fixture, element, auth } = setup();

    await ask(fixture, element, '  ravi@helpdesk.local ');

    expect(auth.requestPasswordReset).toHaveBeenCalledWith('ravi@helpdesk.local');
    const sent = find(element, 'forgot-password-sent-text')?.textContent ?? '';
    expect(sent).toContain('If an account uses');
    expect(sent).toContain('ravi@helpdesk.local');
    expect(sent).toContain('30 minutes');
    expect(find(element, 'forgot-password-form')).toBeNull();
    expect(find(element, 'forgot-password-back-link')?.getAttribute('href')).toBe('/login');
  });

  it('says "if", never "we found you", so it cannot be used to find out who has an account', async () => {
    const { fixture, element } = setup();

    await ask(fixture, element, 'nobody@helpdesk.local');

    const text = element.textContent ?? '';
    expect(text).toContain('If an account uses');
    expect(text).not.toMatch(/we found|no account|does not exist|not found/i);
  });

  it('goes back to the form, with the address kept, to try another one', async () => {
    const { fixture, element } = setup();
    await ask(fixture, element, 'ravi@helpdesk.local');

    find(element, 'forgot-password-again-btn')!.click();
    fixture.detectChanges();

    expect(find(element, 'forgot-password-sent-text')).toBeNull();
    expect((find(element, 'forgot-password-email-input') as HTMLInputElement).value).toBe(
      'ravi@helpdesk.local',
    );
  });

  it('shows the API refusal when too many links were asked for, and does not claim one was sent', async () => {
    const { fixture, element } = setup(
      refusal(429, { detail: 'Too many attempts. Wait a minute and try again.' }),
    );

    await ask(fixture, element, 'ravi@helpdesk.local');

    expect(find(element, 'forgot-password-error-text')?.textContent).toContain(
      'Too many attempts. Wait a minute and try again.',
    );
    expect(find(element, 'forgot-password-sent-text')).toBeNull();
  });

  it("shows the API's field error on the address", async () => {
    const { fixture, element } = setup(
      refusal(400, { errors: { email: ['Enter a valid email address.'] } }),
    );

    await ask(fixture, element, 'a@b.co');

    expect(element.textContent).toContain('Enter a valid email address.');
    expect(find(element, 'forgot-password-error-text')).toBeNull();
    expect(find(element, 'forgot-password-sent-text')).toBeNull();
  });

  it('says so when the server cannot be reached', async () => {
    const { fixture, element } = setup(() =>
      throwError(() => new HttpErrorResponse({ status: 0 })),
    );

    await ask(fixture, element, 'ravi@helpdesk.local');

    expect(find(element, 'forgot-password-error-text')?.textContent).toContain(
      'The server could not be reached.',
    );
  });
});
