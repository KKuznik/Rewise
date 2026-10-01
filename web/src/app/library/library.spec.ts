import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';

import { ArticleStatus, ArticleSummary } from '../articles/articles';
import { AUTH_STORAGE_KEY } from '../auth/auth';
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
    excluded: false,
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
    vi.restoreAllMocks();
    localStorage.clear();
    // A throwing verify() would also skip TestBed's own reset and fail every later spec in this file.
    try {
      httpTesting.verify();
    } finally {
      TestBed.resetTestingModule();
    }
  });

  const el = () => fixture.nativeElement as HTMLElement;

  /** Every visit reads the open session; most specs have none. */
  function noOpenSession(): void {
    httpTesting.expectOne('/api/sessions/open').flush(null, { status: 204, statusText: 'No Content' });
  }

  it('shows the account email and the empty state', async () => {
    noOpenSession();
    httpTesting.expectOne('/api/me').flush({ email: 'me@example.test' });
    httpTesting.expectOne('/api/articles').flush([]);
    await fixture.whenStable();

    expect(el().querySelector('.account')?.textContent).toContain('me@example.test');
    expect(el().querySelector('.empty')?.textContent?.trim()).toBe('No articles yet');
  });

  it('shows loading placeholders until the list arrives', async () => {
    const loading = () => el().querySelector('.articles-loading[role="status"]');
    expect(loading()?.textContent).toContain('Loading your articles…');
    expect(loading()?.querySelectorAll('.skeleton-row')).toHaveLength(3);
    expect(el().querySelector('.empty')).toBeNull();

    noOpenSession();
    httpTesting.expectOne('/api/me').flush({ email: 'me@example.test' });
    httpTesting.expectOne('/api/articles').flush([articleSummary('a1', 'Ready')]);
    await fixture.whenStable();

    expect(loading()).toBeNull();
    expect(el().querySelectorAll('.articles li')).toHaveLength(1);
  });

  it('shows no loading placeholders when the list cannot be loaded', async () => {
    noOpenSession();
    httpTesting.expectOne('/api/me').flush({ email: 'me@example.test' });
    httpTesting.expectOne('/api/articles').flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(el().querySelector('.articles-loading')).toBeNull();
  });

  it('suggests adding the first article in the empty state', async () => {
    noOpenSession();
    httpTesting.expectOne('/api/me').flush({ email: 'me@example.test' });
    httpTesting.expectOne('/api/articles').flush([]);
    await fixture.whenStable();

    expect(el().querySelector('.empty + p.hint')?.textContent?.trim()).toBe(
      'Paste an article you have just read to get your first questions.',
    );
  });

  it('links to adding an article', async () => {
    noOpenSession();
    httpTesting.expectOne('/api/me').flush({ email: 'me@example.test' });
    httpTesting.expectOne('/api/articles').flush([]);
    await fixture.whenStable();

    const link = el().querySelector('a.add-article');
    expect(link?.textContent?.trim()).toBe('Add article');
    expect(link?.getAttribute('href')).toBe('/articles/new');
  });

  it('lists the articles with a link and a status each', async () => {
    noOpenSession();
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
    noOpenSession();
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
    expect(row.querySelector('button.start-test')).toBeNull();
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

  const toggle = (row: Element) => row.querySelector<HTMLButtonElement>('button.toggle-exclusion');

  it('offers "Exclude from sessions" for an included article, without the label', async () => {
    const [row] = await load([articleSummary('a1', 'Ready')]);

    expect(text(toggle(row))).toBe('Exclude from sessions');
    expect(row.querySelector('.excluded')).toBeNull();
  });

  it('labels an excluded article and offers "Include in sessions", keeping the rest of the row', async () => {
    const [row] = await load([articleSummary('a1', 'Ready', { excluded: true })]);

    expect(text(row.querySelector('.excluded'))).toBe('Excluded from sessions');
    expect(text(toggle(row))).toBe('Include in sessions');
    expect(text(row.querySelector('.question-count'))).toBe('5 questions');
    expect(text(row.querySelector('button.start-test'))).toBe('Start test');
  });

  it('shows no exclusion toggle for an article that is not Ready', async () => {
    const [row] = await load([articleSummary('a1', 'Failed')]);

    expect(toggle(row)).toBeNull();
    expect(row.querySelector('.excluded')).toBeNull();
  });

  it('excludes the article from its row and updates that row without reloading the list', async () => {
    const [first, second] = await load([articleSummary('a1', 'Ready'), articleSummary('a2', 'Ready')]);

    toggle(first)?.click();
    fixture.detectChanges();
    // Only the clicked row waits for the save.
    expect(toggle(first)?.disabled).toBe(true);
    expect(text(toggle(first))).toBe('Saving…');
    expect(toggle(second)?.disabled).toBe(false);

    const put = httpTesting.expectOne('/api/articles/a1/exclusion');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ excluded: true });
    put.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();

    httpTesting.expectNone('/api/articles');
    const items = Array.from(el().querySelectorAll('.articles li'));
    expect(items[0].querySelector('a')?.getAttribute('href')).toBe('/articles/a1');
    expect(text(items[0].querySelector('.excluded'))).toBe('Excluded from sessions');
    expect(text(toggle(items[0]))).toBe('Include in sessions');
    expect(toggle(items[0])?.disabled).toBe(false);
    expect(items[1].querySelector('.excluded')).toBeNull();
  });

  it('asks for the list again when a reload was in flight during the exclusion change', async () => {
    const [first, second] = await load([articleSummary('a1', 'Ready'), articleSummary('a2', 'Ready')]);

    // A reload starts (another row's test is gone) and is still unanswered when the exclusion is saved.
    second.querySelector<HTMLButtonElement>('button.start-test')?.click();
    httpTesting.expectOne('/api/articles/a2/tests').flush(null, { status: 404, statusText: 'Not Found' });
    toggle(first)?.click();
    httpTesting.expectOne('/api/articles/a1/exclusion').flush(null, { status: 204, statusText: 'No Content' });

    // The older reload may have read the list before the change: it is cancelled and asked again.
    const [stale, fresh] = httpTesting.match('/api/articles');
    expect(stale.cancelled).toBe(true);
    fresh.flush([articleSummary('a1', 'Ready', { excluded: true })]);
    await fixture.whenStable();

    const items = Array.from(el().querySelectorAll('.articles li'));
    expect(items).toHaveLength(1);
    expect(text(items[0].querySelector('.excluded'))).toBe('Excluded from sessions');
  });

  it('includes an excluded article again', async () => {
    const [row] = await load([articleSummary('a1', 'Ready', { excluded: true })]);

    toggle(row)?.click();
    const put = httpTesting.expectOne('/api/articles/a1/exclusion');
    expect(put.request.body).toEqual({ excluded: false });
    put.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();

    const [updated] = Array.from(el().querySelectorAll('.articles li'));
    expect(updated.querySelector('.excluded')).toBeNull();
    expect(text(toggle(updated))).toBe('Exclude from sessions');
  });

  it.each([
    [409, 'Conflict'],
    [404, 'Not Found'],
  ])('reloads the list when the exclusion change gets %d', async (status, statusText) => {
    const [row] = await load([articleSummary('a1', 'Ready'), articleSummary('a2', 'Ready')]);

    toggle(row)?.click();
    httpTesting.expectOne('/api/articles/a1/exclusion').flush(null, { status, statusText });
    httpTesting.expectOne('/api/articles').flush([articleSummary('a2', 'Ready', { excluded: true })]);
    await fixture.whenStable();

    const items = Array.from(el().querySelectorAll('.articles li'));
    expect(items).toHaveLength(1);
    expect(text(items[0].querySelector('.excluded'))).toBe('Excluded from sessions');
    expect(el().querySelector('[role="alert"]')).toBeNull();
  });

  it('shows a failed exclusion change under its own row and gives the toggle back', async () => {
    const [first, second] = await load([articleSummary('a1', 'Ready'), articleSummary('a2', 'Ready')]);

    toggle(first)?.click();
    httpTesting.expectOne('/api/articles/a1/exclusion').flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(text(first.querySelector('[role="alert"]'))).toBe('Could not update the article. Try again.');
    expect(second.querySelector('[role="alert"]')).toBeNull();
    expect(toggle(first)?.disabled).toBe(false);
    expect(text(toggle(first))).toBe('Exclude from sessions');
    httpTesting.expectNone('/api/articles');
  });

  it('shows an error when the articles cannot be loaded', async () => {
    noOpenSession();
    httpTesting.expectOne('/api/me').flush({ email: 'me@example.test' });
    httpTesting.expectOne('/api/articles').flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(el().querySelector('[role="alert"]')?.textContent).toContain('Could not load your articles');
    expect(el().querySelector('.empty')).toBeNull();
  });

  it('shows an error when the account cannot be loaded', async () => {
    noOpenSession();
    httpTesting.expectOne('/api/me').flush(null, { status: 500, statusText: 'Server Error' });
    httpTesting.expectOne('/api/articles').flush([]);
    await fixture.whenStable();

    expect(el().querySelector('[role="alert"]')?.textContent).toContain('Could not load your account');
  });

  async function loadWithSession(openSession: { id: string } | null): Promise<void> {
    httpTesting.expectOne('/api/me').flush({ email: 'me@example.test' });
    httpTesting.expectOne('/api/articles').flush([]);
    if (openSession === null) {
      noOpenSession();
    } else {
      httpTesting.expectOne('/api/sessions/open').flush(openSession);
    }
    await fixture.whenStable();
  }

  const sessionButton = () => el().querySelector<HTMLButtonElement>('button.start-session');

  function conflict(body: object | null): void {
    httpTesting.expectOne('/api/sessions').flush(body, { status: 409, statusText: 'Conflict' });
  }

  it('offers "Start session" when no session is open, even with no articles', async () => {
    await loadWithSession(null);

    expect(text(sessionButton())).toBe('Start session');
    expect(el().querySelector('a.session-link')).toBeNull();
    expect(el().querySelector('.empty')).not.toBeNull();
  });

  it('has exactly one primary action on the page', async () => {
    const [row] = await load([articleSummary('a1', 'Ready')]);

    expect(row).toBeDefined();
    expect(el().querySelectorAll('.btn-primary')).toHaveLength(1);
    expect(el().querySelector('.btn-primary')?.classList.contains('start-session')).toBe(true);
  });

  it('links "Continue session" to the open session without starting one', async () => {
    await loadWithSession({ id: TEST_ID });

    const link = el().querySelector('a.session-link');
    expect(text(link)).toBe('Continue session');
    expect(link?.getAttribute('href')).toBe(`/tests/${TEST_ID}`);
    expect(sessionButton()).toBeNull();
    httpTesting.expectNone('/api/sessions');
  });

  it('offers "Start session" when the open session cannot be read', async () => {
    httpTesting.expectOne('/api/me').flush({ email: 'me@example.test' });
    httpTesting.expectOne('/api/articles').flush([]);
    httpTesting.expectOne('/api/sessions/open').flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(text(sessionButton())).toBe('Start session');
    expect(el().querySelector('[role="alert"]')).toBeNull();
  });

  it('starts the session and moves to it', async () => {
    await loadWithSession(null);

    sessionButton()?.click();
    fixture.detectChanges();
    expect(sessionButton()?.disabled).toBe(true);
    expect(text(sessionButton())).toBe('Starting…');

    const start = httpTesting.expectOne('/api/sessions');
    expect(start.request.method).toBe('POST');
    start.flush({ id: TEST_ID }, { status: 201, statusText: 'Created' });
    await fixture.whenStable();

    expect(navigate).toHaveBeenCalledWith(`/tests/${TEST_ID}`);
  });

  it('gives the session button back when the navigation is rejected', async () => {
    navigate.mockResolvedValue(false);
    await loadWithSession(null);

    sessionButton()?.click();
    httpTesting.expectOne('/api/sessions').flush({ id: TEST_ID }, { status: 201, statusText: 'Created' });
    await fixture.whenStable();

    expect(sessionButton()?.disabled).toBe(false);
    expect(text(sessionButton())).toBe('Start session');
  });

  it('shows how much material is missing on a 409 and gives the button back', async () => {
    await loadWithSession(null);

    sessionButton()?.click();
    conflict({
      status: 409,
      requiredQuestions: 10,
      availableQuestions: 5,
      missingQuestions: 5,
      articlesAwaitingFirstTest: 1,
      excludedArticles: 0,
    });
    await fixture.whenStable();

    expect(text(el().querySelector('.session [role="alert"]'))).toBe(
      'A session needs 10 questions; you have 5 (5 missing). Finish the first test of 1 article to add their questions.',
    );
    expect(sessionButton()?.disabled).toBe(false);
    expect(navigate).not.toHaveBeenCalled();
  });

  it('shows a generic message when the session cannot start and gives the button back', async () => {
    await loadWithSession(null);

    sessionButton()?.click();
    httpTesting.expectOne('/api/sessions').flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(text(el().querySelector('.session [role="alert"]'))).toBe('Could not start the session. Try again.');
    expect(sessionButton()?.disabled).toBe(false);

    // A second try clears the old message while it waits.
    sessionButton()?.click();
    fixture.detectChanges();
    expect(el().querySelector('.session [role="alert"]')).toBeNull();
    conflict({ status: 409, detail: 'Another session started at the same time; reload the library and try again.' });
    await fixture.whenStable();

    expect(text(el().querySelector('.session [role="alert"]'))).toBe(
      'The session could not start right now. Reload the page and try again.',
    );
  });
});
