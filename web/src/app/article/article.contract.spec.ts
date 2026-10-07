import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';

import { ArticleDetail } from '../articles/articles';
import { articleDetailsFailed, articleDetailsFailedApiKey, articleDetailsReady } from '../../testing/contract';
import { Article } from './article';

// The article screen rendered from the API's own responses (web/src/testing/contract/). The expected
// texts are written out from the fixtures, not read from them: the fixture is the input, not the oracle.

describe('Article on the contract fixtures', () => {
  let fixture: ComponentFixture<Article>;
  let httpTesting: HttpTestingController;

  async function render(article: ArticleDetail): Promise<void> {
    await TestBed.configureTestingModule({
      imports: [Article],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ id: article.id }) } } },
      ],
    }).compileComponents();
    httpTesting = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(Article);
    fixture.detectChanges();
    // Ready and Failed are final: the watch ends after this one answer.
    httpTesting.expectOne(`/api/articles/${article.id}`).flush(article);
    await fixture.whenStable();
  }

  afterEach(() => {
    fixture.destroy();
    httpTesting.verify();
  });

  const el = () => fixture.nativeElement as HTMLElement;
  const text = (node: Element | null | undefined) => node?.textContent?.replace(/\s+/g, ' ').trim();

  it('renders article-details-ready.json', async () => {
    await render(articleDetailsReady());

    expect(text(el().querySelector('h2'))).toBe('Excluded, tested again, test in progress');
    expect(text(el().querySelector('[role="status"]'))).toBe('Ready');
    expect(text(el().querySelector('.question-count'))).toBe('5 questions');
    expect(text(el().querySelector('.post-add-result'))).toBe('Post-add test: 2 correct, 3 incorrect');
    expect(text(el().querySelector('.last-test'))).toBe('Last test: 4 correct, 1 incorrect · Oct 10, 2026');
    expect(text(el().querySelector('.completed-tests'))).toBe('Completed tests: 2');
    const link = el().querySelector('a.test-link');
    expect(text(link)).toBe('Continue test');
    expect(link?.getAttribute('href')).toBe('/tests/00000000-0000-0000-0000-0000000000d8');
    expect(el().querySelector('button.start-test')).toBeNull();
    expect(text(el().querySelector('.excluded'))).toBe(
      'Excluded from sessions — its questions are not drawn into cross-library sessions.',
    );
    expect(text(el().querySelector('button.toggle-exclusion'))).toBe('Include in sessions');
  });

  it('renders article-details-failed.json', async () => {
    await render(articleDetailsFailed());

    expect(text(el().querySelector('h2'))).toBe('Failed');
    expect(text(el().querySelector('[role="status"]'))).toBe('Generation failed');
    expect(text(el().querySelector('[role="alert"]'))).toBe(
      'The question generator could not be reached. Your article is saved.',
    );
    expect(text(el().querySelector('button'))).toBe('Try again');
    expect(el().querySelector('.question-count')).toBeNull();
    expect(el().querySelector('button.toggle-exclusion')).toBeNull();
  });

  it('renders article-details-failed-api-key.json with a link to Settings', async () => {
    await render(articleDetailsFailedApiKey());

    expect(text(el().querySelector('h2'))).toBe('Failed, API key rejected');
    const alert = el().querySelector('[role="alert"]');
    expect(text(alert)).toBe(
      'OpenAI rejected your API key or it has no credit left. Your article is saved. Set your key in Settings, then try again.',
    );
    expect(alert?.querySelector('a')?.getAttribute('href')).toBe('/settings');
    expect(text(el().querySelector('button'))).toBe('Try again');
  });

  it('renders article-details-failed.json without a link to Settings', async () => {
    await render(articleDetailsFailed());

    expect(el().querySelector('[role="alert"] a')).toBeNull();
  });
});
