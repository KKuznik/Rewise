import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';

import { AnswerResult, TestQuestion, TestSession, Tests } from '../tests/tests';

/** Where to continue: the first question without an answer, or past the end when every one has one. */
function firstUnanswered(test: TestSession): number {
  const index = test.questions.findIndex((question) => question.answer === null);
  return index === -1 ? test.questions.length : index;
}

/** The test as it is after the server scored one answer, without asking for it again. */
function withAnswer(test: TestSession, questionId: string, selectedOptionIndex: number, result: AnswerResult): TestSession {
  return {
    ...test,
    completedAt: result.completed ? (test.completedAt ?? new Date().toISOString()) : test.completedAt,
    correctCount: result.correctCount,
    incorrectCount: result.incorrectCount,
    questions: test.questions.map((question) =>
      question.questionId === questionId
        ? {
            ...question,
            answer: {
              selectedOptionIndex,
              isCorrect: result.isCorrect,
              correctOptionIndex: result.correctOptionIndex,
            },
          }
        : question,
    ),
  };
}

@Component({
  selector: 'app-test',
  imports: [RouterLink],
  templateUrl: './test.html',
  styleUrl: './test.css',
})
export class Test implements OnInit {
  private readonly tests = inject(Tests);
  private readonly destroyRef = inject(DestroyRef);
  private readonly id = inject(ActivatedRoute).snapshot.paramMap.get('id') ?? '';

  protected readonly test = signal<TestSession | null>(null);
  /** Index of the question on screen; the questions' length once the result is shown. */
  protected readonly index = signal(0);
  protected readonly notFound = signal(false);
  protected readonly loadFailed = signal(false);
  /** An answer is on its way: the options stay locked until the server has scored it. */
  protected readonly answering = signal(false);
  protected readonly answerError = signal<string | null>(null);

  /** Null once the result is shown. */
  protected readonly current = computed<TestQuestion | null>(() => this.test()?.questions[this.index()] ?? null);
  protected readonly isLast = computed(() => this.index() === (this.test()?.questions.length ?? 0) - 1);

  ngOnInit(): void {
    this.load();
  }

  choose(optionIndex: number): void {
    const test = this.test();
    const question = this.current();
    if (!test || !question || question.answer || this.answering()) {
      return;
    }
    this.answering.set(true);
    this.answerError.set(null);
    this.tests.answer(test.id, question.questionId, optionIndex).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (result) => {
        this.answering.set(false);
        this.test.update((state) => (state ? withAnswer(state, question.questionId, optionIndex, result) : state));
      },
      error: (error: unknown) => {
        this.answering.set(false);
        if (error instanceof HttpErrorResponse && error.status === 409) {
          // Answered or completed elsewhere (another tab): continue from what the server has.
          this.load();
        } else if (error instanceof HttpErrorResponse && error.status === 404) {
          this.notFound.set(true);
        } else {
          this.answerError.set('Could not save your answer. Try again.');
        }
      },
    });
  }

  next(): void {
    this.answerError.set(null);
    this.index.update((index) => index + 1);
  }

  private load(): void {
    this.loadFailed.set(false);
    this.answerError.set(null);
    this.tests.get(this.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (test) => {
        this.test.set(test);
        this.index.set(firstUnanswered(test));
      },
      error: (error: unknown) => {
        if (error instanceof HttpErrorResponse && error.status === 404) {
          this.notFound.set(true);
        } else {
          this.loadFailed.set(true);
        }
      },
    });
  }
}
