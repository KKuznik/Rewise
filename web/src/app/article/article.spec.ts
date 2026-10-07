import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';

import { ArticleDetail, ArticleStatus } from '../articles/articles';
import { articleApiKeyRequired } from '../../testing/contract';
import { Article, formatElapsed } from './article';

const ID = '11111111-1111-1111-1111-111111111111';
const URL = `/api/articles/${ID}`;
const TEST_ID = '22222222-2222-2222-2222-222222222222';
const OPEN_TEST_ID = '33333333-3333-3333-3333-333333333333';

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

const readyArticle = articleDetail('Ready', { questionCount: 5 });

describe('formatElapsed', () => {
  it.each([
    [0, '0 s'],
    [42.7, '42 s'],
    [185, '3 min 5 s'],
    [-3, '0 s'],
  ])('formats %d seconds', (seconds, text) => {
    expect(formatElapsed(seconds)).toBe(text);
  });
});

describe('Article', () => {
  let fixture: ComponentFixture<Article>;
  let httpTesting: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Article],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ id: ID }) } } },
      ],
    }).compileComponents();
    httpTesting = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(Article);
    fixture.detectChanges();
  });

  afterEach(() => {
    fixture.destroy();
    httpTesting.verify();
    vi.restoreAllMocks();
  });

  const el = () => fixture.nativeElement as HTMLElement;
  const status = () => el().querySelector('[role="status"]')?.textContent?.replace(/\s+/g, ' ').trim();

  async function answer(article: ArticleDetail): Promise<void> {
    httpTesting.expectOne(URL).flush(article);
    await fixture.whenStable();
  }

  it('shows the title and "Waiting in queue…" for a queued article', async () => {
    await answer(articleDetail('Queued'));

    expect(el().querySelector('h2')?.textContent).toBe('On spaced repetition');
    expect(status()).toBe('Waiting in queue…');
  });

  it('shows the time since the generation started', async () => {
    vi.spyOn(Date, 'now').mockReturnValue(Date.parse('2026-09-30T10:00:42Z'));
    await answer(articleDetail('Generating', { generationStartedAt: '2026-09-30T10:00:00Z' }));

    expect(status()).toBe('Generating questions… (42 s)');
  });

  it('offers "Start test" for a ready article and never shows its questions or options', async () => {
    await answer(readyArticle);

    expect(status()).toBe('Ready');
    expect(el().querySelector('.question-count')?.textContent?.trim()).toBe('5 questions');
    expect(el().querySelector('button')?.textContent?.trim()).toBe('Start test');
    expect(el().querySelector('.completed-tests')).toBeNull();
    // No question text, no option and no answer key reach the article page.
    expect(el().querySelectorAll('.question, .options, .options li, .correct')).toHaveLength(0);
    expect(el().textContent).not.toContain('correct answer');
  });

  it('starts the test and moves to it', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    await answer(readyArticle);

    el().querySelector<HTMLButtonElement>('button')?.click();
    const start = httpTesting.expectOne(`${URL}/tests`);
    expect(start.request.method).toBe('POST');
    start.flush({ id: TEST_ID }, { status: 201, statusText: 'Created' });
    await fixture.whenStable();

    expect(navigate).toHaveBeenCalledWith(`/tests/${TEST_ID}`);
  });

  it('shows an error when the test cannot start', async () => {
    await answer(readyArticle);

    el().querySelector<HTMLButtonElement>('button')?.click();
    httpTesting.expectOne(`${URL}/tests`).flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(el().querySelector('[role="alert"]')?.textContent).toContain('Could not start the test');
    expect(el().querySelector<HTMLButtonElement>('button')?.disabled).toBe(false);
  });

  it('offers "Continue test" while the post-add test is open', async () => {
    await answer(
      articleDetail('Ready', {
        questionCount: 5,
        openTestId: TEST_ID,
        postAddTest: { id: TEST_ID, completedAt: null, correctCount: 1, incorrectCount: 1 },
      }),
    );

    const link = el().querySelector('a.test-link');
    expect(link?.textContent?.trim()).toBe('Continue test');
    expect(link?.getAttribute('href')).toBe(`/tests/${TEST_ID}`);
    expect(el().querySelector('button.start-test')).toBeNull();
    expect(el().querySelector('.post-add-result')).toBeNull();
  });

  it('shows the result of a completed post-add test and offers the next test', async () => {
    await answer(
      articleDetail('Ready', {
        questionCount: 5,
        postAddTest: { id: TEST_ID, completedAt: '2026-09-30T10:05:00Z', correctCount: 3, incorrectCount: 2 },
        completedTestCount: 1,
      }),
    );

    expect(el().querySelector('.post-add-result')?.textContent?.replace(/\s+/g, ' ').trim()).toBe(
      'Post-add test: 3 correct, 2 incorrect',
    );
    expect(el().querySelector('.last-test')).toBeNull();
    expect(el().querySelector('.completed-tests')?.textContent?.trim()).toBe('Completed tests: 1');
    expect(el().querySelector('a.test-link')).toBeNull();
    expect(el().querySelector('button')?.textContent?.trim()).toBe('Start test');
  });

  it('offers "Continue test" while a later test is open', async () => {
    await answer(
      articleDetail('Ready', {
        questionCount: 5,
        openTestId: OPEN_TEST_ID,
        postAddTest: { id: TEST_ID, completedAt: '2026-09-30T10:05:00Z', correctCount: 3, incorrectCount: 2 },
        completedTestCount: 1,
      }),
    );

    const link = el().querySelector('a.test-link');
    expect(link?.textContent?.trim()).toBe('Continue test');
    expect(link?.getAttribute('href')).toBe(`/tests/${OPEN_TEST_ID}`);
    expect(el().querySelector('.post-add-result')).not.toBeNull();
    expect(el().querySelector('button.start-test')).toBeNull();
  });

  it('shows the last test and the number of completed tests', async () => {
    await answer(
      articleDetail('Ready', {
        questionCount: 5,
        postAddTest: { id: TEST_ID, completedAt: '2026-09-30T10:05:00Z', correctCount: 3, incorrectCount: 2 },
        lastTest: {
          id: OPEN_TEST_ID,
          completedAt: '2026-09-30T12:00:00Z',
          isPostAdd: false,
          correctCount: 4,
          incorrectCount: 1,
        },
        completedTestCount: 2,
      }),
    );

    expect(el().querySelector('.last-test')?.textContent?.replace(/\s+/g, ' ').trim()).toBe(
      'Last test: 4 correct, 1 incorrect · Sep 30, 2026',
    );
    expect(el().querySelector('.completed-tests')?.textContent?.trim()).toBe('Completed tests: 2');
    expect(el().querySelector('button')?.textContent?.trim()).toBe('Start test');
  });

  const toggle = () => el().querySelector<HTMLButtonElement>('button.toggle-exclusion');
  const text = (node: Element | null | undefined) => node?.textContent?.replace(/\s+/g, ' ').trim();

  it('offers "Exclude from sessions" for an included ready article', async () => {
    await answer(readyArticle);

    expect(text(toggle())).toBe('Exclude from sessions');
    expect(el().querySelector('.excluded')).toBeNull();
  });

  it('says an excluded article is out of sessions and offers to include it again', async () => {
    await answer({ ...readyArticle, excluded: true });

    expect(text(el().querySelector('.excluded'))).toBe(
      'Excluded from sessions — its questions are not drawn into cross-library sessions.',
    );
    expect(text(toggle())).toBe('Include in sessions');
    expect(text(el().querySelector('button.start-test'))).toBe('Start test');
  });

  it('shows no exclusion toggle before the article is Ready', async () => {
    await answer(articleDetail('Failed', { error: 'Transient' }));

    expect(toggle()).toBeNull();
  });

  it('changes the exclusion and reads the article again', async () => {
    await answer(readyArticle);

    toggle()?.click();
    fixture.detectChanges();
    expect(toggle()?.disabled).toBe(true);
    expect(text(toggle())).toBe('Saving…');

    const put = httpTesting.expectOne(`${URL}/exclusion`);
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ excluded: true });
    put.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();
    // Shown before the article is read again: a quick second click undoes the change instead of repeating it.
    expect(text(toggle())).toBe('Include in sessions');
    expect(toggle()?.disabled).toBe(false);

    await answer({ ...readyArticle, excluded: true });
    expect(text(toggle())).toBe('Include in sessions');
    expect(toggle()?.disabled).toBe(false);
  });

  it('includes an excluded article again', async () => {
    await answer({ ...readyArticle, excluded: true });

    toggle()?.click();
    const put = httpTesting.expectOne(`${URL}/exclusion`);
    expect(put.request.body).toEqual({ excluded: false });
    put.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();

    await answer(readyArticle);
    expect(el().querySelector('.excluded')).toBeNull();
    expect(text(toggle())).toBe('Exclude from sessions');
  });

  it('reads the article again when the exclusion change gets 409', async () => {
    await answer(readyArticle);

    toggle()?.click();
    httpTesting.expectOne(`${URL}/exclusion`).flush(null, { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();

    await answer({ ...readyArticle, excluded: true });
    expect(text(toggle())).toBe('Include in sessions');
    expect(el().querySelector('[role="alert"]')).toBeNull();
  });

  it('shows "Article not found" when the exclusion change gets 404', async () => {
    await answer(readyArticle);

    toggle()?.click();
    httpTesting.expectOne(`${URL}/exclusion`).flush(null, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();

    expect(el().querySelector('h2')?.textContent).toBe('Article not found');
  });

  it('shows an error when the exclusion change fails and gives the button back', async () => {
    await answer(readyArticle);

    toggle()?.click();
    httpTesting.expectOne(`${URL}/exclusion`).flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(text(el().querySelector('[role="alert"]'))).toBe('Could not update the article. Try again.');
    expect(toggle()?.disabled).toBe(false);
    httpTesting.expectNone(URL);
  });

  it('shows "Article not found" when the test start gets 404', async () => {
    await answer(readyArticle);

    el().querySelector<HTMLButtonElement>('button')?.click();
    httpTesting.expectOne(`${URL}/tests`).flush(null, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();

    expect(el().querySelector('h2')?.textContent).toBe('Article not found');
  });

  it('shows the failure and retries into a new watch', async () => {
    await answer(articleDetail('Failed', { error: 'Transient' }));

    expect(status()).toBe('Generation failed');
    expect(el().querySelector('[role="alert"]')?.textContent).toContain('could not be reached');

    el().querySelector<HTMLButtonElement>('button')?.click();
    const retry = httpTesting.expectOne(`${URL}/retry`);
    expect(retry.request.method).toBe('POST');
    retry.flush(null, { status: 202, statusText: 'Accepted' });
    await fixture.whenStable();

    await answer(readyArticle);
    expect(status()).toBe('Ready');
    expect(el().querySelector('.question-count')?.textContent?.trim()).toBe('5 questions');
  });

  it('shows the missing key under "Try again" when a retry gets 409 api-key-required', async () => {
    await answer(articleDetail('Failed', { error: 'ApiKeyMissing' }));

    expect(el().querySelector('[role="alert"]')?.textContent).toContain('No OpenAI API key is set for your account.');

    el().querySelector<HTMLButtonElement>('button')?.click();
    httpTesting.expectOne(`${URL}/retry`).flush(articleApiKeyRequired(), { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();

    const message = el().querySelector('.api-key-required');
    expect(message?.textContent?.replace(/\s+/g, ' ').trim()).toBe(
      'Add your OpenAI API key in Settings to generate questions.',
    );
    expect(message?.querySelector('a')?.getAttribute('href')).toBe('/settings');
    expect(message?.previousElementSibling?.tagName).toBe('BUTTON');
    httpTesting.expectNone(URL);
    expect(el().querySelector<HTMLButtonElement>('button')?.disabled).toBe(false);
  });

  it('follows the article again when a retry gets a 409 without a code', async () => {
    await answer(articleDetail('Failed', { error: 'Transient' }));

    el().querySelector<HTMLButtonElement>('button')?.click();
    httpTesting.expectOne(`${URL}/retry`).flush({ title: 'Conflict' }, { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();

    await answer(readyArticle);
    expect(status()).toBe('Ready');
    expect(el().querySelector('.api-key-required')).toBeNull();
  });

  it('shows the daily limit message when a retry gets 429', async () => {
    await answer(articleDetail('Failed', { error: 'Permanent' }));

    el().querySelector<HTMLButtonElement>('button')?.click();
    httpTesting
      .expectOne(`${URL}/retry`)
      .flush({ title: 'Daily generation limit reached' }, { status: 429, statusText: 'Too Many Requests' });
    await fixture.whenStable();

    const alerts = Array.from(el().querySelectorAll('[role="alert"]')).map((a) => a.textContent ?? '');
    expect(alerts.some((text) => text.includes('daily limit'))).toBe(true);
    httpTesting.expectNone(URL);
    expect(el().querySelector<HTMLButtonElement>('button')?.disabled).toBe(false);
  });

  it('shows "Article not found" with a link to the library on 404', async () => {
    httpTesting.expectOne(URL).flush(null, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();

    expect(el().querySelector('h2')?.textContent).toBe('Article not found');
    expect(el().querySelector('a')?.getAttribute('href')).toBe('/');
  });

  it('stops polling when destroyed', async () => {
    vi.useFakeTimers();
    try {
      httpTesting.expectOne(URL).flush(articleDetail('Queued'));

      fixture.destroy();
      vi.advanceTimersByTime(60_000);

      httpTesting.expectNone(URL);
    } finally {
      vi.useRealTimers();
    }
  });
});
