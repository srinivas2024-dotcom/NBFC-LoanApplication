import { inject } from '@angular/core';
import { CanActivateFn, CanMatchFn, Router, UrlSegment, UrlTree } from '@angular/router';
import { Role } from '../models';
import { AuthService } from './auth.service';

/**
 * Guards run after the app initializer has tried to restore the session, so `isAuthenticated()` is final.
 * Role checks use canMatch so a remote's code is never even downloaded for a user who may not see it.
 */

function toLogin(router: Router, returnUrl: string): UrlTree {
  return router.createUrlTree(['/login'], { queryParams: returnUrl && returnUrl !== '/' ? { returnUrl } : {} });
}

function urlOf(segments: UrlSegment[]): string {
  return '/' + segments.map((s) => s.path).join('/');
}

/** Signed-in users only. */
export const authGuard: CanMatchFn & CanActivateFn = (_route, stateOrSegments) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  if (auth.isAuthenticated()) return true;
  const url = Array.isArray(stateOrSegments) ? urlOf(stateOrSegments) : stateOrSegments.url;
  return toLogin(router, url);
};

/** Signed-in users holding at least one of the given roles; others get the 403 page. */
export function roleGuard(...roles: Role[]): CanMatchFn & CanActivateFn {
  return (_route, stateOrSegments) => {
    const auth = inject(AuthService);
    const router = inject(Router);
    if (!auth.isAuthenticated()) {
      const url = Array.isArray(stateOrSegments) ? urlOf(stateOrSegments) : stateOrSegments.url;
      return toLogin(router, url);
    }
    return auth.hasAnyRole(...roles) || router.createUrlTree(['/forbidden']);
  };
}

/**
 * Which roles may open each area, most specific prefix first. Mirrors the shell's and remotes' route guards, so a
 * page remembered from one user (e.g. a customer's /applications) is not forced on the next one after sign-in.
 */
const AREA_ROLES: ReadonlyArray<readonly [prefix: string, roles: readonly Role[]]> = [
  ['/applications', ['Customer']],
  ['/review', ['LoanOfficer', 'CreditManager']],
  ['/admin/users', ['Admin']],
  ['/admin/products', ['Admin']],
  ['/admin/authority-limits', ['Admin']],
  ['/admin', ['Admin', 'CreditManager']],
];

/** True when the signed-in user's roles can open this app URL (unknown areas are left to the router). */
export function canOpen(auth: AuthService, url: string): boolean {
  const path = url.split(/[?#]/)[0];
  const area = AREA_ROLES.find(([prefix]) => path === prefix || path.startsWith(prefix + '/'));
  return !area || auth.hasAnyRole(...area[1]);
}

/** Login / register pages: a signed-in user is sent to their home page instead. */
export const guestGuard: CanMatchFn = () => {
  const auth = inject(AuthService);
  return auth.isAuthenticated() ? inject(Router).parseUrl(auth.homeUrl()) : true;
};

/** `redirectTo` for the empty path: role-based landing page. */
export const roleHomeRedirect = (): string => inject(AuthService).homeUrl();
