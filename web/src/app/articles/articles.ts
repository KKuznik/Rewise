import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, defer, map, repeat, retry, takeWhile, throwError, timeout, timer } from 'rxjs';

import { API_TIMEOUT_MS } from '../auth/auth';

export type ArticleStatus = 'Queued' | 'Generating' | 'Ready' | 'Failed';

/** Why a generation failed, as a category: the API never sends the raw error. */
export type GenerationError = 'Transient' | 'InvalidOutput' | 'Permanent' | 'ApiKeyMissing' | 'ApiKeyRejected';

/** The ProblemDetails `code` of the 409 from POST /api/articles and /retry when the account has no API key. */
export const API_KEY_REQUIRED_CODE = 'api-key-required';

/**
 * A 409 of add or retry because the account has no OpenAI API key. Recognised only by the `code`
 * extension: retry has other 409s (not Failed, a concurrent change) that mean something else.
 */
export function isApiKeyRequired(error: unknown): boolean {
  if (!(error instanceof HttpErrorResponse) || error.status !== 409) {
    return false;
  }
  const body: unknown = error.error;
  return typeof body === 'object' && body !== null && (body as Record<string, unknown>)['code'] === API_KEY_REQUIRED_CODE;
}

/** A completed test of the article (post-add or not) and its score. */
export interface CompletedTestSummary {
  id: string;
  completedAt: string;
  /** The article's first test (FR-008). */
  isPostAdd: boolean;
  correctCount: number;
  incorrectCount: number;
}

/** One row of GET /api/articles. */
export interface ArticleSummary {
  id: string;
  title: string;
  status: ArticleStatus;
  createdAt: string;
  /** Zero until the status is Ready. */
  questionCount: number;
  /** Left out of cross-library sessions (FR-006); its history stays. */
  excluded: boolean;
  /** The article's one unfinished test (post-add or not): continue it instead of starting a new one. */
  openTestId: string | null;
  /** The latest completed test of any kind, the post-add one included. */
  lastCompletedTest: CompletedTestSummary | null;
}

/** The article's post-add test (FR-008): its result, or where to continue it. */
export interface PostAddTestSummary {
  id: string;
  /** Null while the test is still open. */
  completedAt: string | null;
  correctCount: number;
  incorrectCount: number;
}

/** GET /api/articles/{id}. Never carries the questions or their answer key: those come through a test. */
export interface ArticleDetail extends Omit<ArticleSummary, 'lastCompletedTest'> {
  generationStartedAt: string | null;
  error: GenerationError | null;
  /** Null until the first test of the article starts. */
  postAddTest: PostAddTestSummary | null;
  /** The latest completed test that is not post-add: the post-add one is postAddTest. */
  lastTest: CompletedTestSummary | null;
  /** Completed tests of the article, the post-add one included. */
  completedTestCount: number;
}

/** Matches the API's default `Articles:*` options; the API's validation stays the source of truth. */
export const ARTICLE_LIMITS = {
  minContentLength: 500,
  maxContentLength: 60000,
  maxTitleLength: 200,
} as const;

/** Pause between the end of one status request and the start of the next. */
export const ARTICLE_POLL_MS = 2000;

/** This many failed status requests in a row end the watch with an error. */
export const WATCH_MAX_CONSECUTIVE_FAILURES = 3;

export function isFinalStatus(status: ArticleStatus): boolean {
  return status === 'Ready' || status === 'Failed';
}

/** What a failed exclusion change means for the page: the article is gone, the data is stale, or a message to show. */
export type ExclusionFailure = 'not-found' | 'conflict' | { message: string };

/** Maps an error of Articles.setExcluded: 404 (a missing or foreign article), 409 (not Ready, or a concurrent change) or anything else. */
export function exclusionFailure(error: unknown): ExclusionFailure {
  if (error instanceof HttpErrorResponse && error.status === 404) {
    return 'not-found';
  }
  if (error instanceof HttpErrorResponse && error.status === 409) {
    return 'conflict';
  }
  return { message: 'Could not update the article. Try again.' };
}

/** A 4xx answer (404, 401 after a failed refresh …) will not change by asking again. */
function isClientError(error: unknown): boolean {
  return error instanceof HttpErrorResponse && error.status >= 400 && error.status < 500;
}

@Injectable({
  providedIn: 'root',
})
export class Articles {
  private readonly http = inject(HttpClient);

  /** Saves the pasted article; generation happens in the background. Emits the new article's id. */
  add(title: string, content: string): Observable<string> {
    return this.http
      .post<{ id: string }>('/api/articles', { title, content })
      .pipe(
        timeout(API_TIMEOUT_MS),
        map((response) => response.id),
      );
  }

  list(): Observable<ArticleSummary[]> {
    return this.http.get<ArticleSummary[]>('/api/articles').pipe(timeout(API_TIMEOUT_MS));
  }

  get(id: string): Observable<ArticleDetail> {
    return this.http
      .get<ArticleDetail>(`/api/articles/${encodeURIComponent(id)}`)
      .pipe(timeout(API_TIMEOUT_MS));
  }

  /** Queues a failed article again. */
  retry(id: string): Observable<void> {
    return this.http
      .post(`/api/articles/${encodeURIComponent(id)}/retry`, null)
      .pipe(
        timeout(API_TIMEOUT_MS),
        map(() => undefined),
      );
  }

  /** Excludes a Ready article from cross-library sessions, or includes it again (FR-006). */
  setExcluded(id: string, excluded: boolean): Observable<void> {
    return this.http
      .put(`/api/articles/${encodeURIComponent(id)}/exclusion`, { excluded })
      .pipe(
        timeout(API_TIMEOUT_MS),
        map(() => undefined),
      );
  }

  /**
   * Polls the article until generation ends: the first request goes out at once, each next one
   * ARTICLE_POLL_MS after the previous answer (never two at a time). Emits every state and completes
   * after Ready or Failed. A failed request is tried again after the same pause; three failures in a
   * row, or any 4xx answer, end the watch with that error.
   */
  watch(id: string): Observable<ArticleDetail> {
    return defer(() => this.get(id)).pipe(
      // Inside the repeat, so each poll starts with a fresh count: only consecutive failures add up.
      retry({
        count: WATCH_MAX_CONSECUTIVE_FAILURES - 1,
        delay: (error: unknown) => (isClientError(error) ? throwError(() => error) : timer(ARTICLE_POLL_MS)),
      }),
      repeat({ delay: ARTICLE_POLL_MS }),
      takeWhile((article) => !isFinalStatus(article.status), true),
    );
  }
}
