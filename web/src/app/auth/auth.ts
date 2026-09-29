import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, catchError, finalize, map, of, share, switchMap, tap, throwError, timeout } from 'rxjs';

/** Registration succeeded but the automatic login after it did not: the account exists. */
export class LoginAfterRegisterError extends Error {
  constructor(cause: unknown) {
    super('The account was created, but logging in failed.', { cause });
  }
}

/** The one localStorage key that holds the session. */
export const AUTH_STORAGE_KEY = 'rewise.auth';

/** A hung API (connection accepted, no answer) fails the call after this long, as in Health. */
export const API_TIMEOUT_MS = 10000;

export interface AuthTokens {
  accessToken: string;
  refreshToken: string;
  /** Epoch milliseconds after which the access token is expired. */
  expiresAt: number;
}

/** What /api/auth/login and /api/auth/refresh return (ASP.NET Core bearer token). */
interface AccessTokenResponse {
  tokenType: string;
  accessToken: string;
  expiresIn: number;
  refreshToken: string;
}

function isAuthTokens(value: unknown): value is AuthTokens {
  if (typeof value !== 'object' || value === null) {
    return false;
  }
  const candidate = value as Record<string, unknown>;
  return (
    typeof candidate['accessToken'] === 'string' &&
    typeof candidate['refreshToken'] === 'string' &&
    typeof candidate['expiresAt'] === 'number'
  );
}

/** Any storage failure (blocked, private mode, corrupt value) reads as logged out. */
function readStoredTokens(): AuthTokens | null {
  try {
    const raw = localStorage.getItem(AUTH_STORAGE_KEY);
    if (raw === null) {
      return null;
    }
    const parsed: unknown = JSON.parse(raw);
    return isAuthTokens(parsed) ? parsed : null;
  } catch {
    return null;
  }
}

/** The single owner of the token state in the frontend. */
@Injectable({
  providedIn: 'root',
})
export class Auth {
  private readonly http = inject(HttpClient);

  private readonly tokens = signal<AuthTokens | null>(readStoredTokens());
  private refreshInFlight: Observable<void> | null = null;
  /** Bumped by clear(): a refresh started in an earlier session is dropped instead of stored. */
  private generation = 0;

  readonly isLoggedIn = computed(() => this.tokens() !== null);

  accessToken(): string | null {
    return this.tokens()?.accessToken ?? null;
  }

  /** Creates the account, then logs in with the same credentials. */
  register(email: string, password: string): Observable<void> {
    return this.http
      .post('/api/auth/register', { email, password })
      .pipe(
        timeout(API_TIMEOUT_MS),
        switchMap(() =>
          this.login(email, password).pipe(
            catchError((cause: unknown) => throwError(() => new LoginAfterRegisterError(cause))),
          ),
        ),
      );
  }

  login(email: string, password: string): Observable<void> {
    return this.http
      .post<AccessTokenResponse>('/api/auth/login', { email, password })
      .pipe(
        timeout(API_TIMEOUT_MS),
        tap((response) => this.store(response)),
        map(() => undefined),
      );
  }

  /** Exchanges the refresh token for new tokens. Concurrent callers share one request. */
  refresh(): Observable<void> {
    if (this.refreshInFlight) {
      return this.refreshInFlight;
    }
    const refreshToken = this.tokens()?.refreshToken;
    if (!refreshToken) {
      return throwError(() => new Error('No refresh token.'));
    }
    // A logout while this request is in flight ends the session; its late answer must not bring it back.
    const generation = this.generation;
    this.refreshInFlight = this.http
      .post<AccessTokenResponse>('/api/auth/refresh', { refreshToken })
      .pipe(
        timeout(API_TIMEOUT_MS),
        switchMap((response) => {
          if (generation !== this.generation) {
            return throwError(() => new Error('The session ended during the refresh.'));
          }
          this.store(response);
          return of(undefined);
        }),
        finalize(() => {
          this.refreshInFlight = null;
        }),
        share(),
      );
    return this.refreshInFlight;
  }

  /** Revokes the refresh tokens server-side. The local tokens are cleared even if that call fails. */
  logout(): Observable<void> {
    return this.http.post('/api/auth/logout', null).pipe(
      timeout(API_TIMEOUT_MS),
      map(() => undefined),
      catchError(() => of(undefined)),
      finalize(() => this.clear()),
    );
  }

  clear(): void {
    this.generation++;
    this.tokens.set(null);
    try {
      localStorage.removeItem(AUTH_STORAGE_KEY);
    } catch {
      // Nothing stored that could be read back.
    }
  }

  private store(response: AccessTokenResponse): void {
    const tokens: AuthTokens = {
      accessToken: response.accessToken,
      refreshToken: response.refreshToken,
      expiresAt: Date.now() + response.expiresIn * 1000,
    };
    this.tokens.set(tokens);
    try {
      localStorage.setItem(AUTH_STORAGE_KEY, JSON.stringify(tokens));
    } catch {
      // Storage unavailable: the session lives in memory for this tab only.
    }
  }
}
