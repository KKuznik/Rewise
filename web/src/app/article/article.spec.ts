import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';

import { ArticleDetail, ArticleStatus } from '../articles/articles';
import { Article, formatElapsed } from './article';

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
    questions: [],
    ...overrides,
  };
}

const readyArticle = articleDetail('Ready', {
  questions: [
    { id: 'q1', position: 1, text: 'What is spaced?', options: ['A', 'B', 'C', 'D'], correctOptionIndex: 2 },
    { id: 'q2', position: 2, text: 'Why repeat?', options: ['E', 'F', 'G', 'H'], correctOptionIndex: 0 },
  ],
});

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

  it('shows the questions with the correct answer marked', async () => {
    await answer(readyArticle);

    expect(status()).toBe('Ready');
    const questions = el().querySelectorAll('.question');
    expect(questions).toHaveLength(2);
    expect(questions[0].querySelector('.question-text')?.textContent).toBe('What is spaced?');
    expect(questions[0].querySelectorAll('.options li')).toHaveLength(4);
    const correct = questions[0].querySelectorAll('.options li.correct');
    expect(correct).toHaveLength(1);
    expect(correct[0].textContent).toContain('C');
    expect(correct[0].textContent).toContain('(correct answer)');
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
    expect(el().querySelectorAll('.question')).toHaveLength(2);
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
