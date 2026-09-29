import { HttpClient, HttpErrorResponse, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';

import { AUTH_STORAGE_KEY, Auth } from './auth';
import { authInterceptor } from './auth.interceptor';

const unauthorized = { status: 401, statusText: 'Unauthorized' };

describe('authInterceptor', () => {
  let http: HttpClient;
  let httpTesting: HttpTestingController;
  let auth: Auth;
  let navigate: ReturnType<typeof vi.spyOn>;

  function setup(loggedIn: boolean): void {
    if (loggedIn) {
      localStorage.setItem(
        AUTH_STORAGE_KEY,
        JSON.stringify({ accessToken: 'access-0', refreshToken: 'refresh-0', expiresAt: 1 }),
      );
    }
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        provideRouter([]),
      ],
    });
    http = TestBed.inject(HttpClient);
    httpTesting = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(Auth);
    navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  }

  const tokens = (suffix: string) => ({
    tokenType: 'Bearer',
    accessToken: `access-${suffix}`,
    expiresIn: 3600,
    refreshToken: `refresh-${suffix}`,
  });

  beforeEach(() => localStorage.clear());

  afterEach(() => {
    httpTesting.verify();
    vi.restoreAllMocks();
    localStorage.clear();
  });

  it('adds the bearer token to /api requests', () => {
    setup(true);

    http.get('/api/me').subscribe();

    const req = httpTesting.expectOne('/api/me');
    expect(req.request.headers.get('Authorization')).toBe('Bearer access-0');
    req.flush({ email: 'me@example.test' });
  });

  it('adds the bearer token to logout', () => {
    setup(true);

    http.post('/api/auth/logout', null).subscribe();

    const req = httpTesting.expectOne('/api/auth/logout');
    expect(req.request.headers.get('Authorization')).toBe('Bearer access-0');
    req.flush(null);
  });

  it.each(['/api/auth/login', '/api/auth/register', '/api/auth/refresh'])(
    'does not add the token to %s',
    (url) => {
      setup(true);

      http.post(url, {}).subscribe();

      const req = httpTesting.expectOne(url);
      expect(req.request.headers.has('Authorization')).toBe(false);
      req.flush(null);
    },
  );

  it('does not add the token outside /api', () => {
    setup(true);

    http.get('/health').subscribe();

    const req = httpTesting.expectOne('/health');
    expect(req.request.headers.has('Authorization')).toBe(false);
    req.flush({ status: 'ok' });
  });

  it('does not add a header when logged out', () => {
    setup(false);

    http.get('/api/me').subscribe({ error: () => undefined });

    const req = httpTesting.expectOne('/api/me');
    expect(req.request.headers.has('Authorization')).toBe(false);
    req.flush({ email: 'x' });
  });

  it('on 401 refreshes once and retries with the new token', () => {
    setup(true);
    const results: unknown[] = [];

    http.get('/api/me').subscribe((body) => results.push(body));
    httpTesting.expectOne('/api/me').flush(null, unauthorized);

    const refresh = httpTesting.expectOne('/api/auth/refresh');
    expect(refresh.request.body).toEqual({ refreshToken: 'refresh-0' });
    refresh.flush(tokens('1'));

    const retry = httpTesting.expectOne('/api/me');
    expect(retry.request.headers.get('Authorization')).toBe('Bearer access-1');
    retry.flush({ email: 'me@example.test' });

    expect(results).toEqual([{ email: 'me@example.test' }]);
    expect(navigate).not.toHaveBeenCalled();
  });

  it('concurrent 401s share one refresh', () => {
    setup(true);
    const results: unknown[] = [];

    http.get('/api/me').subscribe((body) => results.push(body));
    http.get('/api/me').subscribe((body) => results.push(body));
    for (const req of httpTesting.match('/api/me')) {
      req.flush(null, unauthorized);
    }

    httpTesting.expectOne('/api/auth/refresh').flush(tokens('1'));

    const retries = httpTesting.match('/api/me');
    expect(retries).toHaveLength(2);
    for (const retry of retries) {
      expect(retry.request.headers.get('Authorization')).toBe('Bearer access-1');
      retry.flush({ email: 'me@example.test' });
    }
    expect(results).toHaveLength(2);
  });

  it('a retried request that 401s again does not refresh a second time', () => {
    setup(true);
    let error: unknown;

    http.get('/api/me').subscribe({ error: (e: unknown) => (error = e) });
    httpTesting.expectOne('/api/me').flush(null, unauthorized);
    httpTesting.expectOne('/api/auth/refresh').flush(tokens('1'));
    httpTesting.expectOne('/api/me').flush(null, unauthorized);

    httpTesting.expectNone('/api/auth/refresh');
    expect(error).toBeInstanceOf(HttpErrorResponse);
    expect((error as HttpErrorResponse).status).toBe(401);
  });

  it('when the refresh fails, clears the tokens and navigates to /login', () => {
    setup(true);
    let error: unknown;

    http.get('/api/me').subscribe({ error: (e: unknown) => (error = e) });
    httpTesting.expectOne('/api/me').flush(null, unauthorized);
    httpTesting.expectOne('/api/auth/refresh').flush(null, unauthorized);

    httpTesting.expectNone('/api/me');
    expect((error as HttpErrorResponse).status).toBe(401);
    expect(auth.isLoggedIn()).toBe(false);
    expect(localStorage.getItem(AUTH_STORAGE_KEY)).toBeNull();
    expect(navigate).toHaveBeenCalledWith(['/login']);
  });

  it('when logged out, a 401 sends the user to /login without a refresh request', () => {
    setup(false);

    http.get('/api/me').subscribe({ error: () => undefined });
    httpTesting.expectOne('/api/me').flush(null, unauthorized);

    httpTesting.expectNone('/api/auth/refresh');
    expect(navigate).toHaveBeenCalledWith(['/login']);
  });

  it.each(['/api/auth/login', '/api/auth/register', '/api/auth/refresh'])(
    'never refreshes for a 401 from %s',
    (url) => {
      setup(true);
      let status: number | undefined;

      http.post(url, {}).subscribe({ error: (e: HttpErrorResponse) => (status = e.status) });
      httpTesting.expectOne(url).flush(null, unauthorized);

      httpTesting.expectNone('/api/auth/refresh');
      expect(status).toBe(401);
      expect(navigate).not.toHaveBeenCalled();
    },
  );

  it('logout with an expired access token refreshes and retries, so the server can revoke', () => {
    setup(true);

    http.post('/api/auth/logout', null).subscribe();
    httpTesting.expectOne('/api/auth/logout').flush(null, unauthorized);
    httpTesting.expectOne('/api/auth/refresh').flush(tokens('1'));

    const retry = httpTesting.expectOne('/api/auth/logout');
    expect(retry.request.headers.get('Authorization')).toBe('Bearer access-1');
    retry.flush(null, { status: 204, statusText: 'No Content' });
  });

  it('passes other errors through without refreshing', () => {
    setup(true);
    let status: number | undefined;

    http.get('/api/me').subscribe({ error: (e: HttpErrorResponse) => (status = e.status) });
    httpTesting.expectOne('/api/me').flush(null, { status: 500, statusText: 'Server Error' });

    httpTesting.expectNone('/api/auth/refresh');
    expect(status).toBe(500);
  });
});
