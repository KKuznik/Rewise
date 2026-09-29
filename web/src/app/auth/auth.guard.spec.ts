import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';

import { AUTH_STORAGE_KEY } from './auth';
import { authGuard, guestGuard } from './auth.guard';

describe('auth guards', () => {
  function setup(loggedIn: boolean): void {
    if (loggedIn) {
      localStorage.setItem(
        AUTH_STORAGE_KEY,
        JSON.stringify({ accessToken: 'a', refreshToken: 'r', expiresAt: 1 }),
      );
    }
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
  }

  function run(guard: typeof authGuard): unknown {
    return TestBed.runInInjectionContext(() =>
      guard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot),
    );
  }

  function asUrl(result: unknown): string {
    expect(result).toBeInstanceOf(UrlTree);
    return TestBed.inject(Router).serializeUrl(result as UrlTree);
  }

  beforeEach(() => localStorage.clear());
  afterEach(() => localStorage.clear());

  it('authGuard sends anonymous users to /login', () => {
    setup(false);

    expect(asUrl(run(authGuard))).toBe('/login');
  });

  it('authGuard lets logged-in users through', () => {
    setup(true);

    expect(run(authGuard)).toBe(true);
  });

  it('guestGuard sends logged-in users to the library', () => {
    setup(true);

    expect(asUrl(run(guestGuard))).toBe('/');
  });

  it('guestGuard lets anonymous users through', () => {
    setup(false);

    expect(run(guestGuard)).toBe(true);
  });
});
