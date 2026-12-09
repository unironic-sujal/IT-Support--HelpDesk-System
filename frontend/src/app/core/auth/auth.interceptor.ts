import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { environment } from '../../../environments/environment';
import { Notifier } from '../ui/notifier';
import { AuthService } from './auth.service';

const API_PREFIX = `${environment.apiBaseUrl}/api/`;
const LOGIN_URL = `${environment.apiBaseUrl}/api/auth/login`;

export const authInterceptor: HttpInterceptorFn = (request, next) => {
  if (!request.url.startsWith(API_PREFIX)) {
    return next(request);
  }

  const auth = inject(AuthService);
  const notifier = inject(Notifier);
  const isLogin = request.url === LOGIN_URL;
  const token = auth.token;

  const outgoing =
    token && !isLogin ? request.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : request;

  return next(outgoing).pipe(
    catchError((error: unknown) => {
      if (error instanceof HttpErrorResponse && !isLogin) {
        if (error.status === 401) {
          auth.logout('expired');
          notifier.show('Your session expired. Please sign in again.');
        } else if (error.status === 403) {
          notifier.show('You are not allowed to do this.');
        }
      }

      return throwError(() => error);
    }),
  );
};