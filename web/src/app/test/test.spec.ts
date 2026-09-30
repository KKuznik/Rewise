import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';

import { AnswerResult, TestQuestion, TestSession } from '../tests/tests';
import { Test } from './test';

const ARTICLE_ID = '11111111-1111-1111-1111-111111111111';
const TEST_ID = '22222222-2222-2222-2222-222222222222';
const URL = `/api/tests/${TEST_ID}`;
const ANSWERS_URL = `${URL}/answers`;

function question(n: number, answer: TestQuestion['answer'] = null): TestQuestion {
  return { questionId: `q${n}`, position: n, text: `Question text ${n}`, options: ['A', 'B', 'C', 'D'], answer };
}

function session(overrides: Partial<TestSession> = {}): TestSession {
  return {
    id: TEST_ID,
    articleId: ARTICLE_ID,
    articleTitle: 'On spaced repetition',
    isPostAdd: true,
    startedAt: '2026-09-30T10:00:00Z',
    completedAt: null,
    correctCount: 0,
    incorrectCount: 0,
    questions: [question(1), question(2), question(3)],
    ...overrides,
  };
}

function result(overrides: Partial<AnswerResult> = {}): AnswerResult {
  return { isCorrect: true, correctOptionIndex: 1, completed: false, correctCount: 1, incorrectCount: 0, ...overrides };
}

describe('Test', () => {
  let fixture: ComponentFixture<Test>;
  let httpTesting: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Test],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ id: TEST_ID }) } } },
      ],
    }).compileComponents();
    httpTesting = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(Test);
    fixture.detectChanges();
  });

  afterEach(() => {
    httpTesting.verify();
  });

  const el = () => fixture.nativeElement as HTMLElement;
  const text = (selector: string) => el().querySelector(selector)?.textContent?.replace(/\s+/g, ' ').trim();
  const options = () => Array.from(el().querySelectorAll<HTMLButtonElement>('button.option'));

  async function load(test: TestSession): Promise<void> {
    httpTesting.expectOne(URL).flush(test);
    await fixture.whenStable();
  }

  async function choose(index: number): Promise<void> {
    options()[index].click();
    await fixture.whenStable();
  }

  it('resumes at the first question without an answer', async () => {
    await load(
      session({
        correctCount: 1,
        questions: [
          question(1, { selectedOptionIndex: 0, isCorrect: true, correctOptionIndex: 0 }),
          question(2),
          question(3),
        ],
      }),
    );

    expect(text('h2')).toBe('On spaced repetition');
    expect(text('.progress')).toBe('Question 2 of 3');
    expect(text('.question-text')).toBe('Question text 2');
    expect(options()).toHaveLength(4);
    expect(options().every((option) => !option.disabled)).toBe(true);
    expect(el().querySelector('.feedback')).toBeNull();
  });

  it('locks the options while the answer is on its way, then shows the feedback', async () => {
    await load(session());

    await choose(2);
    const req = httpTesting.expectOne(ANSWERS_URL);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ questionId: 'q1', selectedOptionIndex: 2 });
    expect(options().every((option) => option.disabled)).toBe(true);

    req.flush(result({ isCorrect: false, correctOptionIndex: 1, correctCount: 0, incorrectCount: 1 }));
    await fixture.whenStable();

    expect(text('.feedback')).toBe('Incorrect');
    expect(options().every((option) => option.disabled)).toBe(true);
    expect(options()[1].classList).toContain('correct');
    expect(options()[1].textContent).toContain('(correct answer)');
    expect(options()[2].classList).toContain('selected');
    expect(options()[2].textContent).toContain('(your answer)');
    expect(text('button.next')).toBe('Next');

    el().querySelector<HTMLButtonElement>('button.next')?.click();
    await fixture.whenStable();

    expect(text('.progress')).toBe('Question 2 of 3');
    expect(el().querySelector('.feedback')).toBeNull();
  });

  it('shows "Correct" for a correct answer', async () => {
    await load(session());

    await choose(1);
    httpTesting.expectOne(ANSWERS_URL).flush(result());
    await fixture.whenStable();

    expect(text('.feedback')).toBe('Correct');
    expect(options()[1].classList).toContain('correct');
  });

  it('reloads the state from the server on 409', async () => {
    await load(session());

    await choose(0);
    httpTesting
      .expectOne(ANSWERS_URL)
      .flush({ detail: 'This question of the test already has an answer.' }, { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();

    // The first question was answered in another tab: continue from the server's state.
    await load(
      session({
        correctCount: 1,
        questions: [
          question(1, { selectedOptionIndex: 3, isCorrect: true, correctOptionIndex: 3 }),
          question(2),
          question(3),
        ],
      }),
    );

    expect(text('.progress')).toBe('Question 2 of 3');
    expect(options().every((option) => !option.disabled)).toBe(true);
  });

  it('keeps the question open for another click after a failed answer', async () => {
    await load(session());

    await choose(0);
    httpTesting.expectOne(ANSWERS_URL).flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(text('[role="alert"]')).toContain('Could not save your answer');
    expect(options().every((option) => !option.disabled)).toBe(true);

    await choose(1);
    httpTesting.expectOne(ANSWERS_URL).flush(result());
    await fixture.whenStable();
    expect(text('.feedback')).toBe('Correct');
  });

  it('shows the result with the post-add note after the last question', async () => {
    await load(
      session({
        correctCount: 1,
        incorrectCount: 1,
        questions: [
          question(1, { selectedOptionIndex: 0, isCorrect: true, correctOptionIndex: 0 }),
          question(2, { selectedOptionIndex: 0, isCorrect: false, correctOptionIndex: 1 }),
          question(3),
        ],
      }),
    );

    await choose(2);
    httpTesting
      .expectOne(ANSWERS_URL)
      .flush(result({ correctOptionIndex: 2, completed: true, correctCount: 2, incorrectCount: 1 }));
    await fixture.whenStable();

    expect(text('button.next')).toBe('See result');
    el().querySelector<HTMLButtonElement>('button.next')?.click();
    await fixture.whenStable();

    expect(text('.result')).toBe('2 correct, 1 incorrect');
    expect(el().textContent).toContain('does not affect which questions you get in future sessions');
    expect(options()).toHaveLength(0);
    const back = el().querySelector('a');
    expect(back?.textContent).toBe('Back to the article');
    expect(back?.getAttribute('href')).toBe(`/articles/${ARTICLE_ID}`);
  });

  it('shows the result of a completed test without the note when it is not the post-add test', async () => {
    await load(
      session({
        isPostAdd: false,
        completedAt: '2026-09-30T10:05:00Z',
        correctCount: 3,
        incorrectCount: 0,
        questions: [1, 2, 3].map((n) =>
          question(n, { selectedOptionIndex: 0, isCorrect: true, correctOptionIndex: 0 }),
        ),
      }),
    );

    expect(text('.result')).toBe('3 correct, 0 incorrect');
    expect(el().textContent).not.toContain('does not affect');
  });

  it('names a session without an article and shows its result with a link to the library', async () => {
    await load(
      session({
        articleId: null,
        articleTitle: null,
        isPostAdd: false,
        completedAt: '2026-09-30T10:05:00Z',
        correctCount: 2,
        incorrectCount: 1,
        questions: [
          question(1, { selectedOptionIndex: 0, isCorrect: true, correctOptionIndex: 0 }),
          question(2, { selectedOptionIndex: 1, isCorrect: false, correctOptionIndex: 0 }),
          question(3, { selectedOptionIndex: 2, isCorrect: true, correctOptionIndex: 2 }),
        ],
      }),
    );

    expect(text('h2')).toBe('Cross-library session');
    expect(text('.result')).toBe('2 correct, 1 incorrect');
    expect(el().textContent).not.toContain('does not affect');
    const back = el().querySelector('a');
    expect(back?.textContent).toBe('Back to your library');
    expect(back?.getAttribute('href')).toBe('/');
  });

  it('shows "Test not found" with a link to the library on 404', async () => {
    httpTesting.expectOne(URL).flush(null, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();

    expect(text('h2')).toBe('Test not found');
    expect(el().querySelector('a')?.getAttribute('href')).toBe('/');
  });
});
