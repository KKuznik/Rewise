import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { ARTICLE_POLL_MS, ArticleDetail, ArticleStatus, ArticleSummary, Articles, exclusionFailure } from './articles';

const ID = '11111111-1111-1111-1111-111111111111';
const URL = `/api/articles/${ID}`;

function articleDetail(status: ArticleStatus, overrides: Partial<ArticleDetail> = {}): ArticleDetail {
  return {
    id: ID,
    title: 'On spaced repetition',
    status,
    createdAt: '2026-09-30T10:00:00Z',
    generationStartedAt: null,
    error: null,
    questionCount: 0,
    excluded: false,
    openTestId: null,
    postAddTest: null,
    lastTest: null,
    completedTestCount: 0,
    ...overrides,
  };
}

describe('Articles', () => {
  let service: Articles;
  let httpTesting: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(Articles);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('add posts the title and content and emits the new id', () => {
    let id: string | undefined;

    service.add('A title', 'Some content').subscribe((value) => (id = value));
    const req = httpTesting.expectOne('/api/articles');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ title: 'A title', content: 'Some content' });
    req.flush({ id: ID }, { status: 201, statusText: 'Created' });

    expect(id).toBe(ID);
  });

  it('list gets the articles with their test summary', () => {
    const row: ArticleSummary = {
      id: ID,
      title: 't',
      status: 'Ready',
      createdAt: '2026-09-30T10:00:00Z',
      questionCount: 5,
      excluded: false,
      openTestId: null,
      lastCompletedTest: {
        id: '22222222-2222-2222-2222-222222222222',
        completedAt: '2026-09-30T10:05:00Z',
        isPostAdd: true,
        correctCount: 4,
        incorrectCount: 1,
      },
    };
    let received: ArticleSummary[] | undefined;

    service.list().subscribe((articles) => (received = articles));
    httpTesting.expectOne('/api/articles').flush([row]);

    expect(received).toEqual([row]);
  });

  it('retry posts to the retry endpoint', () => {
    let done = false;

    service.retry(ID).subscribe(() => (done = true));
    const req = httpTesting.expectOne(`${URL}/retry`);
    expect(req.request.method).toBe('POST');
    req.flush(null, { status: 202, statusText: 'Accepted' });

    expect(done).toBe(true);
  });

  it.each([true, false])('setExcluded puts the state %s to the exclusion endpoint', (excluded) => {
    let done = false;

    service.setExcluded(ID, excluded).subscribe(() => (done = true));
    const req = httpTesting.expectOne(`${URL}/exclusion`);
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual({ excluded });
    req.flush(null, { status: 204, statusText: 'No Content' });

    expect(done).toBe(true);
  });

  describe('watch', () => {
    beforeEach(() => vi.useFakeTimers());
    afterEach(() => vi.useRealTimers());

    it('asks at once, polls after each answer and completes after the final state', () => {
      const statuses: ArticleStatus[] = [];
      let completed = false;

      service.watch(ID).subscribe({
        next: (article) => statuses.push(article.status),
        complete: () => (completed = true),
      });

      httpTesting.expectOne(URL).flush(articleDetail('Queued'));
      expect(statuses).toEqual(['Queued']);

      // No second request while the pause runs.
      vi.advanceTimersByTime(ARTICLE_POLL_MS - 1);
      httpTesting.expectNone(URL);
      vi.advanceTimersByTime(1);
      httpTesting.expectOne(URL).flush(articleDetail('Generating'));

      vi.advanceTimersByTime(ARTICLE_POLL_MS);
      httpTesting.expectOne(URL).flush(articleDetail('Ready'));

      expect(statuses).toEqual(['Queued', 'Generating', 'Ready']);
      expect(completed).toBe(true);

      vi.advanceTimersByTime(ARTICLE_POLL_MS * 5);
      httpTesting.expectNone(URL);
    });

    it('completes after Failed', () => {
      let completed = false;

      service.watch(ID).subscribe({ complete: () => (completed = true) });
      httpTesting.expectOne(URL).flush(articleDetail('Failed', { error: 'Transient' }));

      expect(completed).toBe(true);
    });

    it('never has two requests in flight', () => {
      service.watch(ID).subscribe();
      const first = httpTesting.expectOne(URL);

      // A slow answer: time passes, but no new request starts until it arrives.
      vi.advanceTimersByTime(ARTICLE_POLL_MS * 3);
      httpTesting.expectNone(URL);

      first.flush(articleDetail('Generating'));
      vi.advanceTimersByTime(ARTICLE_POLL_MS);
      httpTesting.expectOne(URL).flush(articleDetail('Ready'));
    });

    it('keeps polling through a single network error', () => {
      const statuses: ArticleStatus[] = [];
      let failed = false;

      service.watch(ID).subscribe({
        next: (article) => statuses.push(article.status),
        error: () => (failed = true),
      });

      httpTesting.expectOne(URL).error(new ProgressEvent('error'));
      vi.advanceTimersByTime(ARTICLE_POLL_MS);
      httpTesting.expectOne(URL).flush(articleDetail('Generating'));

      // The count starts over after a success: two more failures are still tolerated.
      vi.advanceTimersByTime(ARTICLE_POLL_MS);
      httpTesting.expectOne(URL).error(new ProgressEvent('error'));
      vi.advanceTimersByTime(ARTICLE_POLL_MS);
      httpTesting.expectOne(URL).flush(null, { status: 503, statusText: 'Unavailable' });
      vi.advanceTimersByTime(ARTICLE_POLL_MS);
      httpTesting.expectOne(URL).flush(articleDetail('Ready'));

      expect(failed).toBe(false);
      expect(statuses).toEqual(['Generating', 'Ready']);
    });

    it('ends with an error after three failures in a row', () => {
      let error: unknown;

      service.watch(ID).subscribe({ error: (e: unknown) => (error = e) });

      httpTesting.expectOne(URL).error(new ProgressEvent('error'));
      vi.advanceTimersByTime(ARTICLE_POLL_MS);
      httpTesting.expectOne(URL).error(new ProgressEvent('error'));
      vi.advanceTimersByTime(ARTICLE_POLL_MS);
      expect(error).toBeUndefined();
      httpTesting.expectOne(URL).error(new ProgressEvent('error'));

      expect(error).toBeInstanceOf(HttpErrorResponse);
      vi.advanceTimersByTime(ARTICLE_POLL_MS * 5);
      httpTesting.expectNone(URL);
    });

    it('ends at once on 404', () => {
      let status: number | undefined;

      service.watch(ID).subscribe({ error: (e: HttpErrorResponse) => (status = e.status) });
      httpTesting.expectOne(URL).flush(null, { status: 404, statusText: 'Not Found' });

      expect(status).toBe(404);
      vi.advanceTimersByTime(ARTICLE_POLL_MS * 5);
      httpTesting.expectNone(URL);
    });

    it('stops polling when unsubscribed', () => {
      const subscription = service.watch(ID).subscribe();
      httpTesting.expectOne(URL).flush(articleDetail('Queued'));

      subscription.unsubscribe();
      vi.advanceTimersByTime(ARTICLE_POLL_MS * 5);
      httpTesting.expectNone(URL);
    });
  });
});

describe('exclusionFailure', () => {
  const httpError = (status: number) => new HttpErrorResponse({ status, statusText: 'Error' });

  it('reads 404 as a missing article', () => {
    expect(exclusionFailure(httpError(404))).toBe('not-found');
  });

  it('reads 409 as stale data', () => {
    expect(exclusionFailure(httpError(409))).toBe('conflict');
  });

  it.each([500, 400, 0])('asks to try again on status %d', (status) => {
    expect(exclusionFailure(httpError(status))).toEqual({ message: 'Could not update the article. Try again.' });
  });

  it('asks to try again on an error that is not an HTTP answer (a timeout)', () => {
    expect(exclusionFailure(new Error('Timeout'))).toEqual({ message: 'Could not update the article. Try again.' });
  });
});
