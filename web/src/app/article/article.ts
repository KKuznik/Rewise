import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subscription } from 'rxjs';

import { ArticleDetail, Articles, GenerationError } from '../articles/articles';
import { Tests } from '../tests/tests';

const FAILURE_MESSAGES: Record<GenerationError, string> = {
  Transient: 'The question generator could not be reached.',
  InvalidOutput: 'The generated questions did not pass the checks.',
  Permanent: 'Questions could not be generated for this article.',
};

/** "42 s" or "3 min 5 s". */
export function formatElapsed(seconds: number): string {
  const whole = Math.max(0, Math.floor(seconds));
  const minutes = Math.floor(whole / 60);
  return minutes > 0 ? `${minutes} min ${whole % 60} s` : `${whole} s`;
}

@Component({
  selector: 'app-article',
  imports: [RouterLink],
  templateUrl: './article.html',
  styleUrl: './article.css',
})
export class Article implements OnInit {
  private readonly articles = inject(Articles);
  private readonly tests = inject(Tests);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly id = inject(ActivatedRoute).snapshot.paramMap.get('id') ?? '';

  private watching: Subscription | null = null;

  protected readonly article = signal<ArticleDetail | null>(null);
  protected readonly notFound = signal(false);
  protected readonly loadFailed = signal(false);
  protected readonly retrying = signal(false);
  protected readonly retryError = signal<string | null>(null);
  protected readonly starting = signal(false);
  protected readonly startError = signal<string | null>(null);
  /** Client time of the last status answer: the elapsed time moves on with each poll. */
  private readonly checkedAt = signal(Date.now());

  protected readonly elapsed = computed(() => {
    const startedAt = this.article()?.generationStartedAt;
    return startedAt ? formatElapsed((this.checkedAt() - Date.parse(startedAt)) / 1000) : null;
  });

  protected readonly failureMessage = computed(() => {
    const error = this.article()?.error;
    return error ? FAILURE_MESSAGES[error] : 'Questions could not be generated.';
  });

  constructor() {
    // Polling ends with the component.
    this.destroyRef.onDestroy(() => this.watching?.unsubscribe());
  }

  ngOnInit(): void {
    this.watch();
  }

  retry(): void {
    this.retrying.set(true);
    this.retryError.set(null);
    this.articles.retry(this.id).subscribe({
      next: () => {
        this.retrying.set(false);
        this.watch();
      },
      error: (error: unknown) => {
        this.retrying.set(false);
        if (error instanceof HttpErrorResponse && error.status === 409) {
          // Already queued again (another tab): just follow it.
          this.watch();
        } else if (error instanceof HttpErrorResponse && error.status === 429) {
          this.retryError.set('You have reached the daily limit for generating questions. Try again later.');
        } else if (error instanceof HttpErrorResponse && error.status === 404) {
          this.notFound.set(true);
        } else {
          this.retryError.set('Could not start the generation again. Try again.');
        }
      },
    });
  }

  /** Starts the article's test (or gets the one still open) and moves to it. */
  startTest(): void {
    this.starting.set(true);
    this.startError.set(null);
    this.tests
      .start(this.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (test) =>
          void this.router.navigateByUrl(`/tests/${test.id}`).then((navigated) => {
            // A navigation a guard rejects keeps the page: give the button back.
            if (!navigated) {
              this.starting.set(false);
            }
          }),
        error: (error: unknown) => {
          this.starting.set(false);
          if (error instanceof HttpErrorResponse && error.status === 404) {
            this.notFound.set(true);
          } else if (error instanceof HttpErrorResponse && error.status === 409) {
            this.startError.set(
              'The test could not start right now. Reload the page and try again.',
            );
          } else {
            this.startError.set('Could not start the test. Try again.');
          }
        },
      });
  }

  private watch(): void {
    this.watching?.unsubscribe();
    this.loadFailed.set(false);
    this.watching = this.articles.watch(this.id).subscribe({
      next: (article) => {
        this.checkedAt.set(Date.now());
        this.article.set(article);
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
