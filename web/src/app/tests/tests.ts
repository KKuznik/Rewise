import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, timeout } from 'rxjs';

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

/** POST /api/articles/{id}/tests and GET /api/tests/{id}. */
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
