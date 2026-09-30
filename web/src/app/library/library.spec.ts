import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';

import { ArticleStatus, ArticleSummary } from '../articles/articles';
import { AUTH_STORAGE_KEY, Auth } from '../auth/auth';
import { Library } from './library';

const TEST_ID = '22222222-2222-2222-2222-222222222222';

function articleSummary(
  id: string,
  status: ArticleStatus,
  overrides: Partial<ArticleSummary> = {},
): ArticleSummary {
  return {
    id,
    title: `Article ${id}`,
    status,
    createdAt: '2026-09-30T10:00:00Z',
    questionCount: status === 'Ready' ? 5 : 0,
    openTestId: null,
    lastCompletedTest: null,
    ...overrides,
  };
}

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
      articleSummary('a2', 'Generating', { title: 'Second', createdAt: '2026-09-30T11:00:00Z' }),
      articleSummary('a1', 'Ready', { title: 'First' }),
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

  const text = (node: Element | null | undefined) => node?.textContent?.replace(/\s+/g, ' ').trim();

  async function load(articles: ArticleSummary[]): Promise<Element[]> {
    httpTesting.expectOne('/api/me').flush({ email: 'me@example.test' });
    httpTesting.expectOne('/api/articles').flush(articles);
    await fixture.whenStable();
    return Array.from(el().querySelectorAll('.articles li'));
  }

  it('shows no test summary or action for an article that is not Ready', async () => {
    const [row] = await load([articleSummary('a1', 'Generating')]);

    expect(row.querySelector('.question-count')).toBeNull();
    expect(row.querySelector('.last-test')).toBeNull();
    expect(row.querySelector('.test-link')).toBeNull();
    expect(row.querySelector('button')).toBeNull();
  });

  it('shows the question count and "Not tested yet" for an untested article', async () => {
    const [row] = await load([articleSummary('a1', 'Ready')]);

    expect(text(row.querySelector('.question-count'))).toBe('5 questions');
    expect(text(row.querySelector('.last-test'))).toBe('Not tested yet');
    expect(text(row.querySelector('button.start-test'))).toBe('Start test');
  });

  it('shows the last test result, marked when it was the post-add test', async () => {
    const [postAdd, review] = await load([
      articleSummary('a1', 'Ready', {
        lastCompletedTest: {
          id: 't1',
          completedAt: '2026-09-30T12:00:00Z',
          isPostAdd: true,
          correctCount: 4,
          incorrectCount: 1,
        },
      }),
      articleSummary('a2', 'Ready', {
        lastCompletedTest: {
          id: 't2',
          completedAt: '2026-09-30T12:00:00Z',
          isPostAdd: false,
          correctCount: 2,
          incorrectCount: 3,
        },
      }),
    ]);

    expect(text(postAdd.querySelector('.last-test'))).toBe(
      'Last test: 4 correct, 1 incorrect · Sep 30, 2026 (post-add)',
    );
    expect(text(review.querySelector('.last-test'))).toBe('Last test: 2 correct, 3 incorrect · Sep 30, 2026');
  });

  it('links "Continue test" to the open test without starting one', async () => {
    const [row] = await load([articleSummary('a1', 'Ready', { openTestId: TEST_ID })]);

    const link = row.querySelector('a.test-link');
    expect(text(link)).toBe('Continue test');
    expect(link?.getAttribute('href')).toBe(`/tests/${TEST_ID}`);
    expect(row.querySelector('button')).toBeNull();
    httpTesting.expectNone('/api/articles/a1/tests');
  });

  it('starts the test from its row and moves to it', async () => {
    const [first, second] = await load([articleSummary('a1', 'Ready'), articleSummary('a2', 'Ready')]);

    first.querySelector<HTMLButtonElement>('button.start-test')?.click();
    fixture.detectChanges();
    // Only the clicked row waits for the start.
    expect(first.querySelector<HTMLButtonElement>('button.start-test')?.disabled).toBe(true);
    expect(second.querySelector<HTMLButtonElement>('button.start-test')?.disabled).toBe(false);

    const start = httpTesting.expectOne('/api/articles/a1/tests');
    expect(start.request.method).toBe('POST');
    start.flush({ id: TEST_ID }, { status: 201, statusText: 'Created' });
    await fixture.whenStable();

    expect(navigate).toHaveBeenCalledWith(`/tests/${TEST_ID}`);
  });

  it('gives the button back when the navigation is rejected', async () => {
    navigate.mockResolvedValue(false);
    const [row] = await load([articleSummary('a1', 'Ready')]);

    row.querySelector<HTMLButtonElement>('button.start-test')?.click();
    httpTesting.expectOne('/api/articles/a1/tests').flush({ id: TEST_ID }, { status: 201, statusText: 'Created' });
    await fixture.whenStable();

    expect(row.querySelector<HTMLButtonElement>('button.start-test')?.disabled).toBe(false);
  });

  it('shows a 409 under its own row and gives the button back', async () => {
    const [first, second] = await load([articleSummary('a1', 'Ready'), articleSummary('a2', 'Ready')]);

    first.querySelector<HTMLButtonElement>('button.start-test')?.click();
    httpTesting.expectOne('/api/articles/a1/tests').flush(null, { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();

    expect(first.querySelector('[role="alert"]')?.textContent).toContain('could not start right now');
    expect(second.querySelector('[role="alert"]')).toBeNull();
    expect(first.querySelector<HTMLButtonElement>('button.start-test')?.disabled).toBe(false);
    expect(navigate).not.toHaveBeenCalled();
  });

  it('reloads the list when the article is not found', async () => {
    const [row] = await load([articleSummary('a1', 'Ready'), articleSummary('a2', 'Ready')]);

    row.querySelector<HTMLButtonElement>('button.start-test')?.click();
    httpTesting.expectOne('/api/articles/a1/tests').flush(null, { status: 404, statusText: 'Not Found' });
    httpTesting.expectOne('/api/articles').flush([articleSummary('a2', 'Ready')]);
    await fixture.whenStable();

    const items = Array.from(el().querySelectorAll('.articles li'));
    expect(items).toHaveLength(1);
    expect(items[0].querySelector('a')?.getAttribute('href')).toBe('/articles/a2');
    expect(el().querySelector('[role="alert"]')).toBeNull();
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
