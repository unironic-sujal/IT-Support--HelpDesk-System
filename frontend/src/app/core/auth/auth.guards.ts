import { inject } from '@angular/core';
import { CanActivateFn, Router, UrlTree } from '@angular/router';
import { Role } from './auth.models';
import { AuthService } from './auth.service';
import { safeReturnUrl } from './return-url';

/** The login page, remembering where the visitor was going so they land there after signing in. */
function toLogin(router: Router, wanted: string | undefined): UrlTree {
  const returnUrl = safeReturnUrl(wanted);
  return router.createUrlTree(['/login'], returnUrl ? { queryParams: { returnUrl } } : {});
}

/** The screen for choosing a password, remembering where the person was going so they land there afterwards. */
function toSetPassword(router: Router, wanted: string | undefined | null): UrlTree {
  const returnUrl = safeReturnUrl(wanted);
  return router.createUrlTree(['/set-password'], returnUrl ? { queryParams: { returnUrl } } : {});
}

/** Only signed-in users may enter, and one who still has the password an Admin chose goes to choose their own first. */
export const authGuard: CanActivateFn = (_route, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  if (!auth.isAuthenticated()) {
    return toLogin(router, state?.url);
  }

  return auth.mustChangePassword() ? toSetPassword(router, state?.url) : true;
};

/** The login page is for signed-out users; a signed-in user goes to the page they wanted, or their landing page. */
export const guestGuard: CanActivateFn = (route) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  const user = auth.user();
  if (!user) {
    return true;
  }

  const wanted = route?.queryParamMap?.get('returnUrl');
  return auth.mustChangePassword() ? toSetPassword(router, wanted) : router.parseUrl(safeReturnUrl(wanted) ?? auth.landingPath(user.role));
};

/** The root URL sends everybody to the right place. */
export const landingGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const user = auth.user();
  if (user && auth.mustChangePassword()) {
    return inject(Router).createUrlTree(['/set-password']);
  }

  return inject(Router).createUrlTree([user ? auth.landingPath(user.role) : '/login']);
};

/** The screen for choosing a password is only for a signed-in person who has to; everybody else is sent on. */
export const passwordChangeGuard: CanActivateFn = (route) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  const user = auth.user();
  if (!user) {
    return toLogin(router, undefined);
  }

  if (auth.mustChangePassword()) {
    return true;
  }

  return router.parseUrl(safeReturnUrl(route?.queryParamMap?.get('returnUrl')) ?? auth.landingPath(user.role));
};

/** Only the listed roles may enter; anybody else goes to their own landing page. */
export const roleGuard =
  (...roles: Role[]): CanActivateFn =>
  (_route, state) => {
    const auth = inject(AuthService);
    const router = inject(Router);
    const user = auth.user();

    if (!user) {
      return toLogin(router, state?.url);
    }

    if (auth.mustChangePassword()) {
      return toSetPassword(router, state?.url);
    }

    return roles.includes(user.role) ? true : router.createUrlTree([auth.landingPath(user.role)]);
  };