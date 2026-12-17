import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { environment } from '../../../environments/environment';
import { Notifier } from '../ui/notifier';
import { AuthService } from './auth.service';

const API_PREFIX = `${environment.apiBaseUrl}/api/`;
const LOGIN_URL = `${environment.apiBaseUrl}/api/auth/login`;
const LOGOUT_URL = `${environment.apiBaseUrl}/api/auth/logout`;
const CHANGE_PASSWORD_URL = `${environment.apiBaseUrl}/api/auth/change-password`;

/** The API answers 403 with this code while the account still has to choose its own password. */
function passwordChangeRequired(error: HttpErrorResponse): boolean {
  return (error.error as { code?: string } | null)?.code === 'password_change_required';
}

export const authInterceptor: HttpInterceptorFn = (request, next) => {
  if (!request.url.startsWith(API_PREFIX)) {
    return next(request);
  }

  const auth = inject(AuthService);
  const notifier = inject(Notifier);
  const isLogin = request.url === LOGIN_URL;
  // Signing in and signing out answer for themselves: a refusal there is not an expired session.
  const answersForItself = isLogin || request.url === LOGOUT_URL;
  const token = auth.token;

  const outgoing =
    token && !isLogin ? request.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : request;

  return next(outgoing).pipe(
    catchError((error: unknown) => {
      if (error instanceof HttpErrorResponse && !answersForItself) {
        if (error.status === 401) {
          auth.logout('expired');
          notifier.show('Your session expired. Please sign in again.');
        } else if (error.status === 403 && passwordChangeRequired(error)) {
          auth.requirePasswordChange();
        } else if (error.status === 403 && request.url !== CHANGE_PASSWORD_URL) {
          // Choosing a password shows its own refusal (the account is locked) on the form.
          notifier.show('You are not allowed to do this.');
        }
      }

      return throwError(() => error);
    }),
  );
};