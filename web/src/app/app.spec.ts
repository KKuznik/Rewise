import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';

import { App } from './app';
import { AUTH_STORAGE_KEY, Auth } from './auth/auth';

describe('App', () => {
  let httpTesting: HttpTestingController;

  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    vi.restoreAllMocks();
    localStorage.clear();
    // A throwing verify() would also skip TestBed's own reset and fail every later spec in this file.
    try {
      httpTesting.verify();
    } finally {
      TestBed.resetTestingModule();
    }
  });

  function statusText(element: HTMLElement): string | undefined {
    return element.querySelector('.api-status')?.textContent?.trim();
  }

  it('should create the app', () => {
    const fixture = TestBed.createComponent(App);
    expect(fixture.componentInstance).toBeTruthy();
    fixture.detectChanges();
    httpTesting.expectOne('/health');
  });

  it('shows "Checking API…" while the health request is pending', async () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    httpTesting.expectOne('/health');
    await fixture.whenStable();

    expect(statusText(fixture.nativeElement)).toBe('Checking API…');
  });

  it('shows "API ok" when the API answers ok', async () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    httpTesting.expectOne('/health').flush({ status: 'ok' });
    await fixture.whenStable();

    expect(statusText(fixture.nativeElement)).toBe('API ok');
  });

  it('shows "API unreachable" when the API fails', async () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    httpTesting.expectOne('/health').error(new ProgressEvent('error'));
    await fixture.whenStable();

    expect(statusText(fixture.nativeElement)).toBe('API unreachable');
  });

  function logoutButton(element: HTMLElement): HTMLButtonElement | null {
    return element.querySelector<HTMLButtonElement>('button.logout');
  }

  /** Auth reads the stored session when it is created, so store it before the first inject. */
  function storeSession(): void {
    localStorage.setItem(
      AUTH_STORAGE_KEY,
      JSON.stringify({ accessToken: 'a', refreshToken: 'r', expiresAt: 1 }),
    );
  }

  it('hides "Log out" without a stored session', async () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    httpTesting.expectOne('/health');
    await fixture.whenStable();

    expect(logoutButton(fixture.nativeElement)).toBeNull();
    expect((fixture.nativeElement as HTMLElement).querySelector('a[href="/settings"]')).toBeNull();
  });

  it('shows "Log out" with a stored session', async () => {
    storeSession();
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    httpTesting.expectOne('/health');
    await fixture.whenStable();

    expect(logoutButton(fixture.nativeElement)?.textContent?.trim()).toBe('Log out');
    const settings = (fixture.nativeElement as HTMLElement).querySelector('a[href="/settings"]');
    expect(settings?.textContent?.trim()).toBe('Settings');
  });

  it('logs out and goes to /login', async () => {
    storeSession();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    httpTesting.expectOne('/health');
    await fixture.whenStable();

    logoutButton(fixture.nativeElement)?.click();
    fixture.detectChanges();
    expect(logoutButton(fixture.nativeElement)?.disabled).toBe(true);
    httpTesting.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();

    expect(TestBed.inject(Auth).isLoggedIn()).toBe(false);
    expect(navigate).toHaveBeenCalledWith('/login');
    expect(logoutButton(fixture.nativeElement)).toBeNull();
  });
});
