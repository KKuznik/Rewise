import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { AnswerResult, TestSession, Tests, startSessionFailure, startTestFailure } from './tests';

const ARTICLE_ID = '11111111-1111-1111-1111-111111111111';
const TEST_ID = '22222222-2222-2222-2222-222222222222';
const QUESTION_ID = '33333333-3333-3333-3333-333333333333';

const session: TestSession = {
  id: TEST_ID,
  articleId: ARTICLE_ID,
  articleTitle: 'On spaced repetition',
  isPostAdd: true,
  startedAt: '2026-09-30T10:00:00Z',
  completedAt: null,
  correctCount: 0,
  incorrectCount: 0,
  questions: [],
};

describe('Tests', () => {
  let service: Tests;
  let httpTesting: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(Tests);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('start posts to the article tests endpoint and emits the test', () => {
    let id: string | undefined;

    service.start(ARTICLE_ID).subscribe((test) => (id = test.id));
    const req = httpTesting.expectOne(`/api/articles/${ARTICLE_ID}/tests`);
    expect(req.request.method).toBe('POST');
    req.flush(session, { status: 201, statusText: 'Created' });

    expect(id).toBe(TEST_ID);
  });

  it('get reads the test', () => {
    let title: string | null | undefined;

    service.get(TEST_ID).subscribe((test) => (title = test.articleTitle));
    const req = httpTesting.expectOne(`/api/tests/${TEST_ID}`);
    expect(req.request.method).toBe('GET');
    req.flush(session);

    expect(title).toBe('On spaced repetition');
  });

  it('answer posts the question and the selected option', () => {
    const result: AnswerResult = {
      isCorrect: false,
      correctOptionIndex: 2,
      completed: false,
      correctCount: 0,
      incorrectCount: 1,
    };
    let received: AnswerResult | undefined;

    service.answer(TEST_ID, QUESTION_ID, 1).subscribe((value) => (received = value));
    const req = httpTesting.expectOne(`/api/tests/${TEST_ID}/answers`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ questionId: QUESTION_ID, selectedOptionIndex: 1 });
    req.flush(result);

    expect(received).toEqual(result);
  });

  it('startSession posts to the sessions endpoint and emits the session', () => {
    let id: string | undefined;

    service.startSession().subscribe((test) => (id = test.id));
    const req = httpTesting.expectOne('/api/sessions');
    expect(req.request.method).toBe('POST');
    req.flush({ ...session, articleId: null, articleTitle: null, isPostAdd: false }, { status: 201, statusText: 'Created' });

    expect(id).toBe(TEST_ID);
  });

  it('openSession emits the id of the open session', () => {
    let id: string | null | undefined;

    service.openSession().subscribe((value) => (id = value));
    const req = httpTesting.expectOne('/api/sessions/open');
    expect(req.request.method).toBe('GET');
    req.flush({ id: TEST_ID });

    expect(id).toBe(TEST_ID);
  });

  it('openSession emits null on 204', () => {
    let id: string | null | undefined;

    service.openSession().subscribe((value) => (id = value));
    httpTesting.expectOne('/api/sessions/open').flush(null, { status: 204, statusText: 'No Content' });

    expect(id).toBeNull();
  });
});

describe('startTestFailure', () => {
  const httpError = (status: number) => new HttpErrorResponse({ status, statusText: 'Error' });

  it('reads 404 as a missing article', () => {
    expect(startTestFailure(httpError(404))).toBe('not-found');
  });

  it('asks for a reload on 409', () => {
    expect(startTestFailure(httpError(409))).toEqual({
      message: 'The test could not start right now. Reload the page and try again.',
    });
  });

  it.each([500, 0])('asks to try again on status %d', (status) => {
    expect(startTestFailure(httpError(status))).toEqual({ message: 'Could not start the test. Try again.' });
  });

  it('asks to try again on an error that is not an HTTP answer (a timeout)', () => {
    expect(startTestFailure(new Error('Timeout'))).toEqual({ message: 'Could not start the test. Try again.' });
  });
});

describe('startSessionFailure', () => {
  const shortage = (articlesAwaitingFirstTest: number, excludedArticles = 0) =>
    new HttpErrorResponse({
      status: 409,
      statusText: 'Conflict',
      error: {
        status: 409,
        detail: 'A session needs 10 questions; the library has 4 (6 missing).',
        requiredQuestions: 10,
        availableQuestions: 4,
        missingQuestions: 6,
        articlesAwaitingFirstTest,
        excludedArticles,
      },
    });

  it('says how many questions are missing on a 409 with the counters', () => {
    expect(startSessionFailure(shortage(0))).toEqual({
      message: 'A session needs 10 questions; you have 4 (6 missing).',
    });
  });

  it('adds the articles waiting for their first test (one article)', () => {
    expect(startSessionFailure(shortage(1))).toEqual({
      message:
        'A session needs 10 questions; you have 4 (6 missing). Finish the first test of 1 article to add their questions.',
    });
  });

  it('adds the articles waiting for their first test (several articles)', () => {
    expect(startSessionFailure(shortage(3))).toEqual({
      message:
        'A session needs 10 questions; you have 4 (6 missing). Finish the first test of 3 articles to add their questions.',
    });
  });

  it('adds the excluded articles after the first-test sentence', () => {
    expect(startSessionFailure(shortage(1, 2))).toEqual({
      message:
        'A session needs 10 questions; you have 4 (6 missing). Finish the first test of 1 article to add their questions. 2 articles excluded from sessions — include them to use their questions.',
    });
  });

  it('adds one excluded article without articles waiting for their first test', () => {
    expect(startSessionFailure(shortage(0, 1))).toEqual({
      message:
        'A session needs 10 questions; you have 4 (6 missing). 1 article excluded from sessions — include them to use their questions.',
    });
  });

  it('asks for a reload on a 409 without excludedArticles, like one without the counters', () => {
    const error = new HttpErrorResponse({
      status: 409,
      statusText: 'Conflict',
      error: {
        status: 409,
        requiredQuestions: 10,
        availableQuestions: 4,
        missingQuestions: 6,
        articlesAwaitingFirstTest: 1,
      },
    });
    expect(startSessionFailure(error)).toEqual({
      message: 'The session could not start right now. Reload the page and try again.',
    });
  });

  it('asks for a reload on a 409 with only some of the counters, never showing "undefined"', () => {
    const error = new HttpErrorResponse({
      status: 409,
      statusText: 'Conflict',
      error: { status: 409, missingQuestions: 6 },
    });
    expect(startSessionFailure(error)).toEqual({
      message: 'The session could not start right now. Reload the page and try again.',
    });
  });

  it('asks for a reload on a 409 without the counters (a lost race)', () => {
    const error = new HttpErrorResponse({
      status: 409,
      statusText: 'Conflict',
      error: { status: 409, detail: 'Another session started at the same time; reload the library and try again.' },
    });
    expect(startSessionFailure(error)).toEqual({
      message: 'The session could not start right now. Reload the page and try again.',
    });
  });

  it.each([500, 0])('asks to try again on status %d', (status) => {
    expect(startSessionFailure(new HttpErrorResponse({ status, statusText: 'Error' }))).toEqual({
      message: 'Could not start the session. Try again.',
    });
  });

  it('asks to try again on an error that is not an HTTP answer (a timeout)', () => {
    expect(startSessionFailure(new Error('Timeout'))).toEqual({ message: 'Could not start the session. Try again.' });
  });
});
