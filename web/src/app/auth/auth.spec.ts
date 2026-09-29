import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { API_TIMEOUT_MS, AUTH_STORAGE_KEY, Auth, AuthTokens } from './auth';

const tokenResponse = (suffix: string) => ({
  tokenType: 'Bearer',
  accessToken: `access-${suffix}`,
  expiresIn: 3600,
  refreshToken: `refresh-${suffix}`,
});

function storedTokens(): AuthTokens | null {
  const raw = localStorage.getItem(AUTH_STORAGE_KEY);
  return raw === null ? null : (JSON.parse(raw) as AuthTokens);
}

describe('Auth', () => {
  let httpTesting: HttpTestingController;

  function setup(): Auth {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    httpTesting = TestBed.inject(HttpTestingController);
    return TestBed.inject(Auth);
  }

  function seed(tokens: AuthTokens): void {
    localStorage.setItem(AUTH_STORAGE_KEY, JSON.stringify(tokens));
  }

  beforeEach(() => localStorage.clear());

  afterEach(() => {
    httpTesting.verify();
    vi.restoreAllMocks();
    localStorage.clear();
  });

  it('starts logged out with empty storage', () => {
    const auth = setup();

    expect(auth.isLoggedIn()).toBe(false);
    expect(auth.accessToken()).toBeNull();
  });

  it('restores the session from storage', () => {
    seed({ accessToken: 'a', refreshToken: 'r', expiresAt: 1 });
    const auth = setup();

    expect(auth.isLoggedIn()).toBe(true);
    expect(auth.accessToken()).toBe('a');
  });

  it('treats a corrupt stored value as logged out', () => {
    localStorage.setItem(AUTH_STORAGE_KEY, '{not json');
    const auth = setup();

    expect(auth.isLoggedIn()).toBe(false);
  });

  it('treats a storage read failure as logged out', () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('blocked');
    });
    const auth = setup();

    expect(auth.isLoggedIn()).toBe(false);
  });

  it('login posts the credentials and stores the tokens with an expiry', () => {
    vi.spyOn(Date, 'now').mockReturnValue(1_000_000);
    const auth = setup();
    let done = false;

    auth.login('me@example.test', 'correct horse battery').subscribe(() => (done = true));
    const req = httpTesting.expectOne('/api/auth/login');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ email: 'me@example.test', password: 'correct horse battery' });
    req.flush(tokenResponse('1'));

    expect(done).toBe(true);
    expect(auth.isLoggedIn()).toBe(true);
    expect(auth.accessToken()).toBe('access-1');
    expect(storedTokens()).toEqual({
      accessToken: 'access-1',
      refreshToken: 'refresh-1',
      expiresAt: 1_000_000 + 3600 * 1000,
    });
  });

  it('keeps the session in memory when storage cannot be written', () => {
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('quota');
    });
    const auth = setup();

    auth.login('me@example.test', 'pw').subscribe();
    httpTesting.expectOne('/api/auth/login').flush(tokenResponse('1'));

    expect(auth.isLoggedIn()).toBe(true);
  });

  it('login failure leaves the user logged out', () => {
    const auth = setup();
    let failed = false;

    auth.login('me@example.test', 'wrong').subscribe({ error: () => (failed = true) });
    httpTesting.expectOne('/api/auth/login').flush(null, { status: 401, statusText: 'Unauthorized' });

    expect(failed).toBe(true);
    expect(auth.isLoggedIn()).toBe(false);
  });

  it('register posts the credentials, then logs in', () => {
    const auth = setup();
    let done = false;

    auth.register('me@example.test', 'correct horse battery').subscribe(() => (done = true));
    const register = httpTesting.expectOne('/api/auth/register');
    expect(register.request.body).toEqual({ email: 'me@example.test', password: 'correct horse battery' });
    register.flush(null);

    const login = httpTesting.expectOne('/api/auth/login');
    expect(login.request.body).toEqual({ email: 'me@example.test', password: 'correct horse battery' });
    login.flush(tokenResponse('1'));

    expect(done).toBe(true);
    expect(auth.isLoggedIn()).toBe(true);
  });

  it('register failure does not log in', () => {
    const auth = setup();
    let failed = false;

    auth.register('me@example.test', 'short').subscribe({ error: () => (failed = true) });
    httpTesting
      .expectOne('/api/auth/register')
      .flush({ errors: { PasswordTooShort: ['too short'] } }, { status: 400, statusText: 'Bad Request' });

    httpTesting.expectNone('/api/auth/login');
    expect(failed).toBe(true);
    expect(auth.isLoggedIn()).toBe(false);
  });

  it('refresh sends the refresh token and replaces the tokens', () => {
    seed({ accessToken: 'access-0', refreshToken: 'refresh-0', expiresAt: 1 });
    const auth = setup();

    auth.refresh().subscribe();
    const req = httpTesting.expectOne('/api/auth/refresh');
    expect(req.request.body).toEqual({ refreshToken: 'refresh-0' });
    req.flush(tokenResponse('1'));

    expect(auth.accessToken()).toBe('access-1');
    expect(storedTokens()?.refreshToken).toBe('refresh-1');
  });

  it('refresh is single-flight: concurrent callers share one request', () => {
    seed({ accessToken: 'access-0', refreshToken: 'refresh-0', expiresAt: 1 });
    const auth = setup();
    const completed: string[] = [];

    auth.refresh().subscribe(() => completed.push('first'));
    auth.refresh().subscribe(() => completed.push('second'));
    httpTesting.expectOne('/api/auth/refresh').flush(tokenResponse('1'));

    expect(completed).toEqual(['first', 'second']);

    // Once settled, the next refresh is a new request.
    auth.refresh().subscribe();
    httpTesting.expectOne('/api/auth/refresh').flush(tokenResponse('2'));
    expect(auth.accessToken()).toBe('access-2');
  });

  it('refresh fails without a request when there is no refresh token', () => {
    const auth = setup();
    let failed = false;

    auth.refresh().subscribe({ error: () => (failed = true) });

    httpTesting.expectNone('/api/auth/refresh');
    expect(failed).toBe(true);
  });

  it('a failed refresh is shared and a later refresh tries again', () => {
    seed({ accessToken: 'access-0', refreshToken: 'refresh-0', expiresAt: 1 });
    const auth = setup();
    let failures = 0;

    auth.refresh().subscribe({ error: () => failures++ });
    auth.refresh().subscribe({ error: () => failures++ });
    httpTesting.expectOne('/api/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });
    expect(failures).toBe(2);

    auth.refresh().subscribe();
    httpTesting.expectOne('/api/auth/refresh').flush(tokenResponse('1'));
  });

  it('a refresh that answers after logout does not restore the session', () => {
    seed({ accessToken: 'access-0', refreshToken: 'refresh-0', expiresAt: 1 });
    const auth = setup();
    let failed = false;

    auth.refresh().subscribe({ error: () => (failed = true) });
    const refresh = httpTesting.expectOne('/api/auth/refresh');

    auth.logout().subscribe();
    httpTesting.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });
    refresh.flush(tokenResponse('1'));

    expect(failed).toBe(true);
    expect(auth.isLoggedIn()).toBe(false);
    expect(localStorage.getItem(AUTH_STORAGE_KEY)).toBeNull();
  });

  it('login fails when the API does not answer in time', () => {
    vi.useFakeTimers();
    try {
      const auth = setup();
      let failed = false;

      auth.login('me@example.test', 'correct horse battery').subscribe({ error: () => (failed = true) });
      const req = httpTesting.expectOne('/api/auth/login');

      vi.advanceTimersByTime(API_TIMEOUT_MS - 1);
      expect(failed).toBe(false);

      vi.advanceTimersByTime(1);
      expect(failed).toBe(true);
      expect(req.cancelled).toBe(true);
      expect(auth.isLoggedIn()).toBe(false);
    } finally {
      vi.useRealTimers();
    }
  });

  it('logout posts to the API and clears the tokens', () => {
    seed({ accessToken: 'access-0', refreshToken: 'refresh-0', expiresAt: 1 });
    const auth = setup();
    let done = false;

    auth.logout().subscribe(() => (done = true));
    const req = httpTesting.expectOne('/api/auth/logout');
    expect(req.request.method).toBe('POST');
    req.flush(null, { status: 204, statusText: 'No Content' });

    expect(done).toBe(true);
    expect(auth.isLoggedIn()).toBe(false);
    expect(localStorage.getItem(AUTH_STORAGE_KEY)).toBeNull();
  });

  it('logout clears the tokens even when the API call fails', () => {
    seed({ accessToken: 'access-0', refreshToken: 'refresh-0', expiresAt: 1 });
    const auth = setup();
    let done = false;

    auth.logout().subscribe(() => (done = true));
    httpTesting.expectOne('/api/auth/logout').error(new ProgressEvent('error'));

    expect(done).toBe(true);
    expect(auth.isLoggedIn()).toBe(false);
    expect(localStorage.getItem(AUTH_STORAGE_KEY)).toBeNull();
  });
});
