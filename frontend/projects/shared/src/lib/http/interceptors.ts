import { HttpContextToken, HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, switchMap, throwError } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { NBFC_CONFIG } from '../config';
import { ToastService } from '../ui/toast';
import { ApiError } from './api-error';

/** Set on a request to stop the error interceptor from raising a global toast (the caller shows the error). */
export const SILENT_ERRORS = new HttpContextToken<boolean>(() => false);

const RETRIED = new HttpContextToken<boolean>(() => false);
const ANONYMOUS_AUTH_ENDPOINT = /\/auth\/(login|register|refresh|logout)$/;

/** Outermost: turns every failure into an ApiError and raises a toast for problems the page cannot fix. */
export const errorInterceptor: HttpInterceptorFn = (req, next) => {
  const toasts = inject(ToastService);
  return next(req).pipe(
    catchError((err: unknown) => {
      const error = ApiError.from(err);
      const global = error.status === 0 || error.status === 429 || error.status >= 500;
      if (global && !req.context.get(SILENT_ERRORS)) toasts.error(error.message);
      return throwError(() => error);
    }),
  );
};

/** Correlates browser requests with gateway/service logs in Loki. */
export const correlationIdInterceptor: HttpInterceptorFn = (req, next) => {
  if (req.headers.has('X-Correlation-Id')) return next(req);
  const id = typeof crypto !== 'undefined' && 'randomUUID' in crypto ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`;
  return next(req.clone({ setHeaders: { 'X-Correlation-Id': id } }));
};

/**
 * Attaches the bearer token to gateway calls. On a 401 it refreshes once (shared with any other request
 * that failed at the same time) and replays the request; if the refresh fails the session is over.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(AuthService);
  const { apiBaseUrl } = inject(NBFC_CONFIG);

  if (!req.url.startsWith(apiBaseUrl) || ANONYMOUS_AUTH_ENDPOINT.test(req.url)) return next(req);

  return next(withToken(req, auth.accessToken())).pipe(
    catchError((err: unknown) => {
      if (!(err instanceof HttpErrorResponse) || err.status !== 401 || req.context.get(RETRIED) || !auth.isAuthenticated()) {
        return throwError(() => err);
      }
      return auth.refresh().pipe(
        catchError(() => {
          auth.sessionExpired();
          return throwError(() => err);
        }),
        switchMap((token) => next(withToken(req.clone({ context: req.context.set(RETRIED, true) }), token))),
      );
    }),
  );
};

function withToken(req: HttpRequest<unknown>, token: string | null): HttpRequest<unknown> {
  return token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req;
}
