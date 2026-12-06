import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';
import { Role } from './models';

/**
 * UX only - real authorization is enforced by the API. A user who is not logged in is sent to
 * the login page with the requested address (e.g. from a Web Push click), so after signing in
 * they land on that event instead of the home screen.
 */
export const roleGuard = (role: Role): CanActivateFn => (_route, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  if (!auth.isLoggedIn()) return router.createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
  return auth.role() === role ? true : router.parseUrl(auth.homeFor(auth.role()));
};
