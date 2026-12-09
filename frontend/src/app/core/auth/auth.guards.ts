import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { Role } from './auth.models';
import { AuthService } from './auth.service';

/** Only signed-in users may enter. */
export const authGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  return auth.isAuthenticated() ? true : inject(Router).createUrlTree(['/login']);
};

/** The login page is for signed-out users; a signed-in user goes to their landing page. */
export const guestGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const user = auth.user();
  return user ? inject(Router).createUrlTree([auth.landingPath(user.role)]) : true;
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
  () => {
    const auth = inject(AuthService);
    const router = inject(Router);
    const user = auth.user();

    if (!user) {
      return router.createUrlTree(['/login']);
    }

    return roles.includes(user.role) ? true : router.createUrlTree([auth.landingPath(user.role)]);
  };