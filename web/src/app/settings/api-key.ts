import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map, timeout } from 'rxjs';

import { API_TIMEOUT_MS } from '../auth/auth';

/** GET /api/settings/api-key. Never the key itself: only its last four characters. */
export interface ApiKeyStatus {
  configured: boolean;
  /** False when the API's generator needs no key (the Development-only Sample generator). */
  required: boolean;
  last4: string | null;
  updatedAt: string | null;
}

/**
 * The API checks a key with OpenAI (up to 10 s) before it saves it, so the save waits longer than other
 * calls: a client timeout first would hide the API's own answer (503) behind the generic message.
 */
export const API_KEY_SAVE_TIMEOUT_MS = 20000;

/** What a failed save means for the page: a message for the key field, or one for the whole form. */
export type ApiKeyFailure = { field: string } | { message: string };

/** The first message for `apiKey` from the API's ValidationProblem, if there is one. */
function apiKeyFieldError(error: HttpErrorResponse): string | undefined {
  const body: unknown = error.error;
  const errors =
    typeof body === 'object' && body !== null ? (body as Record<string, unknown>)['errors'] : undefined;
  if (typeof errors !== 'object' || errors === null) {
    return undefined;
  }
  const messages = (errors as Record<string, unknown>)['apiKey'];
  return Array.isArray(messages) && typeof messages[0] === 'string' ? messages[0] : undefined;
}

/** Maps an error of ApiKeys.save: 400 (the key was rejected), 429 (too many attempts), 503 (OpenAI unreachable) or anything else. */
export function apiKeyFailure(error: unknown): ApiKeyFailure {
  if (error instanceof HttpErrorResponse && error.status === 400) {
    const field = apiKeyFieldError(error);
    return field ? { field } : { message: 'The key was not accepted. Check it and try again.' };
  }
  if (error instanceof HttpErrorResponse && error.status === 429) {
    return { message: 'Too many attempts. Try again in an hour.' };
  }
  if (error instanceof HttpErrorResponse && error.status === 503) {
    return { message: 'Could not reach OpenAI to check the key. Try again.' };
  }
  return { message: 'Could not save the key. Try again.' };
}

/** The account's own OpenAI API key, used only to generate its questions (FR-007). */
@Injectable({
  providedIn: 'root',
})
export class ApiKeys {
  private readonly http = inject(HttpClient);

  status(): Observable<ApiKeyStatus> {
    return this.http.get<ApiKeyStatus>('/api/settings/api-key').pipe(timeout(API_TIMEOUT_MS));
  }

  /** The API checks the key with OpenAI before it saves it; it replaces the saved one. */
  save(apiKey: string): Observable<void> {
    return this.http
      .put('/api/settings/api-key', { apiKey })
      .pipe(
        timeout(API_KEY_SAVE_TIMEOUT_MS),
        map(() => undefined),
      );
  }

  remove(): Observable<void> {
    return this.http
      .delete('/api/settings/api-key')
      .pipe(
        timeout(API_TIMEOUT_MS),
        map(() => undefined),
      );
  }
}
