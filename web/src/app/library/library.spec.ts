import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';

import { AUTH_STORAGE_KEY, Auth } from '../auth/auth';
import { Library } from './library';

describe('Library', () => {
  let fixture: ComponentFixture<Library>;
  let httpTesting: HttpTestingController;
  let navigate: ReturnType<typeof vi.spyOn>;

  beforeEach(async () => {
    localStorage.clear();
    localStorage.setItem(
      AUTH_STORAGE_KEY,
      JSON.stringify({ accessToken: 'a', refreshToken: 'r', expiresAt: 1 }),
    );
    await TestBed.configureTestingModule({
      imports: [Library],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    httpTesting = TestBed.inject(HttpTestingController);
    navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    fixture = TestBed.createComponent(Library);
    fixture.detectChanges();
  });

  afterEach(() => {
    httpTesting.verify();
    vi.restoreAllMocks();
    localStorage.clear();
  });

  const el = () => fixture.nativeElement as HTMLElement;

  it('shows the account email and the empty state', async () => {
    httpTesting.expectOne('/api/me').flush({ email: 'me@example.test' });
    httpTesting.expectOne('/api/articles').flush([]);
    await fixture.whenStable();

    expect(el().querySelector('.account')?.textContent).toContain('me@example.test');
    expect(el().querySelector('.empty')?.textContent?.trim()).toBe('No articles yet');
  });

  it('links to adding an article', async () => {
    httpTesting.expectOne('/api/me').flush({ email: 'me@example.test' });
    httpTesting.expectOne('/api/articles').flush([]);
    await fixture.whenStable();

    const link = el().querySelector('a.add-article');
    expect(link?.textContent?.trim()).toBe('Add article');
    expect(link?.getAttribute('href')).toBe('/articles/new');
  });

  it('lists the articles with a link and a status each', async () => {
    httpTesting.expectOne('/api/me').flush({ email: 'me@example.test' });
    httpTesting.expectOne('/api/articles').flush([
      { id: 'a2', title: 'Second', status: 'Generating', createdAt: '2026-09-30T11:00:00Z' },
      { id: 'a1', title: 'First', status: 'Ready', createdAt: '2026-09-30T10:00:00Z' },
    ]);
    await fixture.whenStable();

    const items = Array.from(el().querySelectorAll('.articles li'));
    expect(items).toHaveLength(2);
    expect(items[0].querySelector('a')?.textContent).toBe('Second');
    expect(items[0].querySelector('a')?.getAttribute('href')).toBe('/articles/a2');
    expect(items[0].querySelector('.article-status')?.textContent).toBe('Generating questions');
    expect(items[1].querySelector('.article-status')?.textContent).toBe('Ready');
    expect(el().querySelector('.empty')).toBeNull();
  });

  it('shows an error when the articles cannot be loaded', async () => {
    httpTesting.expectOne('/api/me').flush({ email: 'me@example.test' });
    httpTesting.expectOne('/api/articles').flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(el().querySelector('[role="alert"]')?.textContent).toContain('Could not load your articles');
    expect(el().querySelector('.empty')).toBeNull();
  });

  it('shows an error when the account cannot be loaded', async () => {
    httpTesting.expectOne('/api/me').flush(null, { status: 500, statusText: 'Server Error' });
    httpTesting.expectOne('/api/articles').flush([]);
    await fixture.whenStable();

    expect(el().querySelector('[role="alert"]')?.textContent).toContain('Could not load your account');
  });

  it('logs out and goes to /login', async () => {
    httpTesting.expectOne('/api/me').flush({ email: 'me@example.test' });
    httpTesting.expectOne('/api/articles').flush([]);
    await fixture.whenStable();

    el().querySelector<HTMLButtonElement>('button')?.click();
    httpTesting.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();

    expect(TestBed.inject(Auth).isLoggedIn()).toBe(false);
    expect(navigate).toHaveBeenCalledWith('/login');
  });
});
