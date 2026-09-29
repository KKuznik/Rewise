import { HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, switchMap, throwError } from 'rxjs';

import { Auth } from './auth';

/** Endpoints called before there is a token: never given one. */
const ANONYMOUS_PATHS = ['/api/auth/login', '/api/auth/register', '/api/auth/refresh'];

function pathOf(url: string): string {
  return url.split(/[?#]/, 1)[0];
}

function isApi(path: string): boolean {
  return path === '/api' || path.startsWith('/api/');
}

function withToken<T>(req: HttpRequest<T>, token: string | null): HttpRequest<T> {
  return token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req;
}

/**
 * Adds the bearer token to /api requests. On a 401 it refreshes once and retries;
 * if the refresh fails, the session is over and the user goes to /login.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const path = pathOf(req.url);
  if (!isApi(path) || ANONYMOUS_PATHS.includes(path)) {
    return next(req);
  }

  const auth = inject(Auth);
  const router = inject(Router);

  return next(withToken(req, auth.accessToken())).pipe(
    catchError((error: unknown) => {
      // Logout refreshes too: with an expired access token it must still reach the server to revoke
      // the refresh token. Login/register/refresh returned above, so no auth call can loop.
      if (!(error instanceof HttpErrorResponse) || error.status !== 401) {
        return throwError(() => error);
      }
      return auth.refresh().pipe(
        catchError(() => {
          auth.clear();
          void router.navigate(['/login']);
          return throwError(() => error);
        }),
        // The retry goes straight to `next`: a second 401 reaches the caller, not another refresh.
        switchMap(() => next(withToken(req, auth.accessToken()))),
      );
    }),
  );
};
