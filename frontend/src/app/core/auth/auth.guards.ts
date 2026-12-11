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

/** Only signed-in users may enter. */
export const authGuard: CanActivateFn = (_route, state) => {
  const auth = inject(AuthService);
  return auth.isAuthenticated() ? true : toLogin(inject(Router), state?.url);
};

/** The login page is for signed-out users; a signed-in user goes to the page they wanted, or their landing page. */
export const guestGuard: CanActivateFn = (route) => {
  const auth = inject(AuthService);
  const user = auth.user();
  if (!user) {
    return true;
  }

  const wanted = safeReturnUrl(route?.queryParamMap?.get('returnUrl'));
  return inject(Router).parseUrl(wanted ?? auth.landingPath(user.role));
};

/** The root URL sends everybody to the right place. */
export const landingGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const user = auth.user();
  return inject(Router).createUrlTree([user ? auth.landingPath(user.role) : '/login']);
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

    return roles.includes(user.role) ? true : router.createUrlTree([auth.landingPath(user.role)]);
  };