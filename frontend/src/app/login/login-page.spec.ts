import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { AuthService } from '../core/auth/auth.service';
import { LoginPage } from './login-page';

const find = (root: ParentNode, id: string) =>
  root.querySelector<HTMLElement>(`[data-testid="${id}"]`);

function type(root: ParentNode, id: string, value: string) {
  const input = find(root, id) as HTMLInputElement;
  input.value = value;
  input.dispatchEvent(new Event('input'));
}

function setup(detail: string) {
  const refused = new HttpErrorResponse({ status: 401, error: { status: 401, detail } });
  const auth = { login: vi.fn(() => throwError(() => refused)) };
  TestBed.configureTestingModule({
    imports: [LoginPage],
    providers: [provideRouter([]), { provide: AuthService, useValue: auth }],
  });

  const fixture = TestBed.createComponent(LoginPage);
  fixture.detectChanges();
  return { fixture, element: fixture.nativeElement as HTMLElement, auth };
}

describe('LoginPage', () => {
  it('does not tell visitors how accounts are locked, and offers the way back in', () => {
    const { element } = setup('');

    expect(find(element, 'login-card')?.textContent).not.toMatch(
      /locked|accounts lock|attempts|minutes/i,
    );
    expect(find(element, 'login-forgot-link')?.getAttribute('href')).toBe('/forgot-password');
  });

  it('does not show visitors how long a session lasts or which version is running', () => {
    const { element } = setup('');

    expect(element.textContent).toContain('Internal Portal');
    expect(element.textContent).not.toMatch(/session|build|spec v/i);
  });

  it('shows the answer of the API when a sign-in is refused', async () => {
    const { fixture, element, auth } = setup('We could not sign you in.');

    type(element, 'login-email-input', 'ravi@helpdesk.local');
    type(element, 'login-password-input', 'Wrong_Pass_1!');
    find(element, 'login-submit-btn')!.click();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(auth.login).toHaveBeenCalledOnce();
    expect(find(element, 'login-error-text')?.textContent).toBe('We could not sign you in.');
  });
});
