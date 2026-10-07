import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { apiKeyStatusSet } from '../../testing/contract';
import { ApiKeyStatus, ApiKeys, apiKeyFailure } from './api-key';

const URL = '/api/settings/api-key';

describe('ApiKeys', () => {
  let service: ApiKeys;
  let httpTesting: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(ApiKeys);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('status gets the key status', () => {
    const status = apiKeyStatusSet();
    let received: ApiKeyStatus | undefined;

    service.status().subscribe((value) => (received = value));
    const req = httpTesting.expectOne(URL);
    expect(req.request.method).toBe('GET');
    req.flush(status);

    expect(received).toEqual(status);
  });

  it('save puts the key', () => {
    let done = false;

    service.save('sk-test').subscribe(() => (done = true));
    const req = httpTesting.expectOne(URL);
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual({ apiKey: 'sk-test' });
    req.flush(null, { status: 204, statusText: 'No Content' });

    expect(done).toBe(true);
  });

  it('remove deletes the key', () => {
    let done = false;

    service.remove().subscribe(() => (done = true));
    const req = httpTesting.expectOne(URL);
    expect(req.request.method).toBe('DELETE');
    req.flush(null, { status: 204, statusText: 'No Content' });

    expect(done).toBe(true);
  });
});

describe('apiKeyFailure', () => {
  const response = (status: number, error: unknown = null) =>
    new HttpErrorResponse({ status, error, url: URL });

  it('passes the field message of a 400 through', () => {
    const error = response(400, { errors: { apiKey: ['OpenAI did not accept this key.'] } });

    expect(apiKeyFailure(error)).toEqual({ field: 'OpenAI did not accept this key.' });
  });

  it('gives a form message for a 400 without a field message', () => {
    expect(apiKeyFailure(response(400, { title: 'Bad Request' }))).toEqual({
      message: 'The key was not accepted. Check it and try again.',
    });
  });

  it('maps 429 to the attempt limit', () => {
    expect(apiKeyFailure(response(429))).toEqual({ message: 'Too many attempts. Try again in an hour.' });
  });

  it('maps 503 to OpenAI being unreachable', () => {
    expect(apiKeyFailure(response(503))).toEqual({ message: 'Could not reach OpenAI to check the key. Try again.' });
  });

  it.each([409, 500, 0])('gives the generic message for %d', (status) => {
    expect(apiKeyFailure(response(status))).toEqual({ message: 'Could not save the key. Try again.' });
  });

  it('gives the generic message for a non-HTTP error', () => {
    expect(apiKeyFailure(new Error('timeout'))).toEqual({ message: 'Could not save the key. Try again.' });
  });
});
