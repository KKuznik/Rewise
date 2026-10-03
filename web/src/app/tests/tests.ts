import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map, timeout } from 'rxjs';

import { API_TIMEOUT_MS } from '../auth/auth';

/** The answer to one question of a test: only here does the correct option reach the client. */
export interface TestAnswer {
  selectedOptionIndex: number;
  isCorrect: boolean;
  correctOptionIndex: number;
}

/** One question of a test. No answer key: the correct option comes only with the answer. */
export interface TestQuestion {
  questionId: string;
  position: number;
  text: string;
  /** Always four. */
  options: string[];
  /** Null until the question is answered. */
  answer: TestAnswer | null;
}

/** POST /api/articles/{id}/tests, POST /api/sessions and GET /api/tests/{id}. */
export interface TestSession {
  id: string;
  /** Null for a cross-library session. */
  articleId: string | null;
  articleTitle: string | null;
  /** The article's first test (FR-008): its answers never feed question selection. */
  isPostAdd: boolean;
  startedAt: string;
  completedAt: string | null;
  correctCount: number;
  incorrectCount: number;
  questions: TestQuestion[];
}

/** POST /api/tests/{id}/answers. */
export interface AnswerResult {
  isCorrect: boolean;
  correctOptionIndex: number;
  completed: boolean;
  correctCount: number;
  incorrectCount: number;
}

/** What a failed start of a test means for the page: the article is gone, or a message to show. */
export type StartTestFailure = 'not-found' | { message: string };

/** Maps an error of Tests.start: 404 (a missing or foreign article), 409 (the article is not Ready) or anything else. */
export function startTestFailure(error: unknown): StartTestFailure {
  if (error instanceof HttpErrorResponse && error.status === 404) {
    return 'not-found';
  }
  if (error instanceof HttpErrorResponse && error.status === 409) {
    return { message: 'The test could not start right now. Reload the page and try again.' };
  }
  return { message: 'Could not start the test. Try again.' };
}

/** GET /api/sessions/open when a session is open (otherwise 204). */
export interface OpenSession {
  id: string;
}

/** The counters of a 409 from POST /api/sessions when the pool is below the threshold. */
export interface SessionShortage {
  requiredQuestions: number;
  availableQuestions: number;
  missingQuestions: number;
  articlesAwaitingFirstTest: number;
  /** Ready articles excluded from the draw (FR-006). */
  excludedArticles: number;
}

const SHORTAGE_FIELDS: readonly (keyof SessionShortage)[] = [
  'requiredQuestions',
  'availableQuestions',
  'missingQuestions',
  'articlesAwaitingFirstTest',
  'excludedArticles',
];

/** All five counters must be numbers: a partial body falls back to the generic 409 message, never to "undefined". */
function isSessionShortage(body: unknown): body is SessionShortage {
  if (typeof body !== 'object' || body === null) {
    return false;
  }
  const counters = body as Partial<Record<keyof SessionShortage, unknown>>;
  return SHORTAGE_FIELDS.every((field) => typeof counters[field] === 'number');
}

/** Maps an error of Tests.startSession: 409 with the pool counters (too little material), another 409 or anything else. */
export function startSessionFailure(error: unknown): { message: string } {
  if (error instanceof HttpErrorResponse && error.status === 409) {
    const body: unknown = error.error;
    if (isSessionShortage(body)) {
      const shortage = `A session needs ${body.requiredQuestions} questions; you have ${body.availableQuestions} (${body.missingQuestions} missing).`;
      const sentences = [shortage];
      const awaiting = body.articlesAwaitingFirstTest;
      if (awaiting > 0) {
        sentences.push(
          `Finish the first test of ${awaiting} ${awaiting === 1 ? 'article' : 'articles'} to add their questions.`,
        );
      }
      const excluded = body.excludedArticles;
      if (excluded > 0) {
        sentences.push(
          `${excluded} ${excluded === 1 ? 'article' : 'articles'} excluded from sessions — include them to use their questions.`,
        );
      }
      return { message: sentences.join(' ') };
    }
    return { message: 'The session could not start right now. Reload the page and try again.' };
  }
  return { message: 'Could not start the session. Try again.' };
}

@Injectable({
  providedIn: 'root',
})
export class Tests {
  private readonly http = inject(HttpClient);

  /** Starts a test of a Ready article, or returns the one still open. */
  start(articleId: string): Observable<TestSession> {
    return this.http
      .post<TestSession>(`/api/articles/${encodeURIComponent(articleId)}/tests`, null)
      .pipe(timeout(API_TIMEOUT_MS));
  }

  /** Starts a cross-library session (FR-009), or returns the one still open. */
  startSession(): Observable<TestSession> {
    return this.http.post<TestSession>('/api/sessions', null).pipe(timeout(API_TIMEOUT_MS));
  }

  /** The id of the account's unfinished session, or null when there is none (204). */
  openSession(): Observable<string | null> {
    return this.http.get<OpenSession | null>('/api/sessions/open').pipe(
      timeout(API_TIMEOUT_MS),
      map((session) => session?.id ?? null),
    );
  }

  get(testId: string): Observable<TestSession> {
    return this.http
      .get<TestSession>(`/api/tests/${encodeURIComponent(testId)}`)
      .pipe(timeout(API_TIMEOUT_MS));
  }

  answer(testId: string, questionId: string, selectedOptionIndex: number): Observable<AnswerResult> {
    return this.http
      .post<AnswerResult>(`/api/tests/${encodeURIComponent(testId)}/answers`, { questionId, selectedOptionIndex })
      .pipe(timeout(API_TIMEOUT_MS));
  }
}
