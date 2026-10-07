import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';

import { ApiKeyStatus } from '../settings/api-key';
import { ARTICLE_LIMITS } from '../articles/articles';
import { apiKeyStatusEmpty, apiKeyStatusSet, articleApiKeyRequired } from '../../testing/contract';
import { ArticleNew } from './article-new';

const ID = '11111111-1111-1111-1111-111111111111';
const KEY_STATUS_URL = '/api/settings/api-key';

describe('ArticleNew', () => {
  let fixture: ComponentFixture<ArticleNew>;
  let httpTesting: HttpTestingController;
  let navigate: ReturnType<typeof vi.spyOn>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ArticleNew],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    httpTesting = TestBed.inject(HttpTestingController);
    navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    fixture = TestBed.createComponent(ArticleNew);
    await fixture.whenStable();
  });

  /** The form asks for the key status when it opens; most cases run with a saved key. */
  async function keyStatus(status: ApiKeyStatus): Promise<void> {
    httpTesting.expectOne(KEY_STATUS_URL).flush(status);
    await fixture.whenStable();
  }

  beforeEach(async () => {
    await keyStatus(apiKeyStatusSet());
  });

  afterEach(() => {
    httpTesting.verify();
    vi.restoreAllMocks();
  });

  const el = () => fixture.nativeElement as HTMLElement;
  const button = () => el().querySelector<HTMLButtonElement>('button[type="submit"]');

  async function fill(title: string, content: string): Promise<void> {
    const titleInput = el().querySelector<HTMLInputElement>('input');
    const contentInput = el().querySelector<HTMLTextAreaElement>('textarea');
    if (!titleInput || !contentInput) {
      throw new Error('form fields missing');
    }
    titleInput.value = title;
    titleInput.dispatchEvent(new Event('input'));
    contentInput.value = content;
    contentInput.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  }

  async function submit(): Promise<void> {
    el().querySelector('form')?.dispatchEvent(new Event('submit'));
    await fixture.whenStable();
  }

  const validContent = 'x'.repeat(ARTICLE_LIMITS.minContentLength);

  it('counts the characters as the API does (trimmed)', async () => {
    await fill('', `  ${'a'.repeat(42)}  `);

    expect(el().querySelector('#content-count')?.textContent).toContain(`42 / ${ARTICLE_LIMITS.maxContentLength}`);
  });

  it('does not call the API for too short content', async () => {
    await fill('', `${'x'.repeat(ARTICLE_LIMITS.minContentLength - 1)}   `);
    await submit();

    httpTesting.expectNone('/api/articles');
    expect(el().querySelector('.field-error')?.textContent).toContain('Paste between 500 and 60000');
  });

  it('does not call the API for too long content', async () => {
    await fill('', 'x'.repeat(ARTICLE_LIMITS.maxContentLength + 1));
    await submit();

    httpTesting.expectNone('/api/articles');
    expect(el().querySelectorAll('.field-error')).toHaveLength(1);
  });

  it('does not call the API for a too long title', async () => {
    await fill('t'.repeat(ARTICLE_LIMITS.maxTitleLength + 1), validContent);
    await submit();

    httpTesting.expectNone('/api/articles');
    expect(el().querySelector('.field-error')?.textContent).toContain('at most 200 characters');
  });

  it('posts the article, disables submit while pending and opens the article', async () => {
    await fill('My title', validContent);
    await submit();

    const req = httpTesting.expectOne('/api/articles');
    expect(req.request.body).toEqual({ title: 'My title', content: validContent });
    expect(button()?.disabled).toBe(true);

    req.flush({ id: ID }, { status: 201, statusText: 'Created' });
    await fixture.whenStable();

    expect(navigate).toHaveBeenCalledWith(`/articles/${ID}`);
  });

  it('shows the field message from a 400', async () => {
    await fill('', validContent);
    await submit();

    httpTesting
      .expectOne('/api/articles')
      .flush(
        { errors: { content: ['Content must be between 500 and 60000 characters (got 499).'] } },
        { status: 400, statusText: 'Bad Request' },
      );
    await fixture.whenStable();

    expect(el().querySelector('.field-error')?.textContent).toContain('(got 499)');
    expect(button()?.disabled).toBe(false);
    expect(navigate).not.toHaveBeenCalled();
  });

  it('shows the daily limit message on 429', async () => {
    await fill('', validContent);
    await submit();

    httpTesting
      .expectOne('/api/articles')
      .flush({ title: 'Daily generation limit reached' }, { status: 429, statusText: 'Too Many Requests' });
    await fixture.whenStable();

    expect(el().querySelector('[role="alert"]')?.textContent).toContain('daily limit');
    expect(navigate).not.toHaveBeenCalled();
  });

  it('shows a generic error when the API fails', async () => {
    await fill('', validContent);
    await submit();

    httpTesting.expectOne('/api/articles').flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(el().querySelector('[role="alert"]')?.textContent?.trim()).toBe('Could not add the article. Try again.');
  });

  it('keeps the pasted text and links to Settings on 409 api-key-required', async () => {
    await fill('My title', validContent);
    await submit();

    httpTesting.expectOne('/api/articles').flush(articleApiKeyRequired(), { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();

    const alert = el().querySelector('[role="alert"]');
    expect(alert?.textContent?.replace(/\s+/g, ' ').trim()).toBe(
      'Add your OpenAI API key in Settings to generate questions.',
    );
    expect(alert?.querySelector('a')?.getAttribute('href')).toBe('/settings');
    expect(el().querySelector<HTMLInputElement>('input')?.value).toBe('My title');
    expect(el().querySelector<HTMLTextAreaElement>('textarea')?.value).toBe(validContent);
    expect(button()?.disabled).toBe(false);
    expect(navigate).not.toHaveBeenCalled();
  });

  it('shows a generic error for a 409 without the api-key-required code', async () => {
    await fill('', validContent);
    await submit();

    httpTesting.expectOne('/api/articles').flush({ title: 'Conflict' }, { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();

    expect(el().querySelector('[role="alert"]')?.textContent?.trim()).toBe('Could not add the article. Try again.');
    expect(el().querySelector('.api-key-required')).toBeNull();
  });

  it('shows no key hint while a key is saved', () => {
    expect(el().querySelector('.api-key-hint')).toBeNull();
  });
});

describe('ArticleNew without an API key', () => {
  let fixture: ComponentFixture<ArticleNew>;
  let httpTesting: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ArticleNew],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    httpTesting = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ArticleNew);
    await fixture.whenStable();
  });

  afterEach(() => {
    httpTesting.verify();
  });

  const el = () => fixture.nativeElement as HTMLElement;

  it('shows the hint with a link to Settings above a usable form', async () => {
    httpTesting.expectOne(KEY_STATUS_URL).flush(apiKeyStatusEmpty());
    await fixture.whenStable();

    const hint = el().querySelector('.api-key-hint');
    expect(hint?.textContent?.replace(/\s+/g, ' ').trim()).toBe(
      'Add your OpenAI API key in Settings to generate questions.',
    );
    expect(hint?.querySelector('a')?.getAttribute('href')).toBe('/settings');
    expect(el().querySelector<HTMLButtonElement>('button[type="submit"]')?.disabled).toBe(false);
  });

  it('shows no hint when the generator needs no key', async () => {
    httpTesting.expectOne(KEY_STATUS_URL).flush({ ...apiKeyStatusEmpty(), required: false });
    await fixture.whenStable();

    expect(el().querySelector('.api-key-hint')).toBeNull();
  });

  it('shows no hint when the status cannot be read', async () => {
    httpTesting.expectOne(KEY_STATUS_URL).flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(el().querySelector('.api-key-hint')).toBeNull();
  });
});
