import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { Subscription, timeout } from 'rxjs';

import { ArticleStatus, ArticleSummary, Articles, exclusionFailure } from '../articles/articles';
import { API_TIMEOUT_MS, Auth } from '../auth/auth';
import { Tests, startSessionFailure, startTestFailure } from '../tests/tests';

interface Me {
  email: string;
}

const STATUS_LABELS: Record<ArticleStatus, string> = {
  Queued: 'Waiting in queue',
  Generating: 'Generating questions',
  Ready: 'Ready',
  Failed: 'Generation failed',
};

@Component({
  selector: 'app-library',
  imports: [DatePipe, RouterLink],
  templateUrl: './library.html',
  styleUrl: './library.css',
})
export class Library implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(Auth);
  private readonly articles = inject(Articles);
  private readonly tests = inject(Tests);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  /** The list request in flight, if any. */
  private listing: Subscription | null = null;

  protected readonly email = signal<string | null>(null);
  protected readonly loadFailed = signal(false);
  protected readonly loggingOut = signal(false);
  /** Null until the list has loaded. */
  protected readonly articleList = signal<ArticleSummary[] | null>(null);
  protected readonly articlesFailed = signal(false);
  protected readonly statusLabels = STATUS_LABELS;
  /** Articles whose test is starting: only their own row's button is disabled. */
  protected readonly starting = signal<ReadonlySet<string>>(new Set());
  /** Articles whose exclusion is being saved: only their own row's toggle is disabled. */
  protected readonly toggling = signal<ReadonlySet<string>>(new Set());
  /** A failed start's or exclusion change's message, shown under that article's row: the latest one wins. */
  protected readonly startErrors = signal<Readonly<Record<string, string>>>({});
  /** The account's unfinished cross-library session; null when there is none or it could not be read. */
  protected readonly openSessionId = signal<string | null>(null);
  protected readonly sessionStarting = signal(false);
  protected readonly sessionError = signal<string | null>(null);

  ngOnInit(): void {
    this.http.get<Me>('/api/me').pipe(timeout(API_TIMEOUT_MS)).subscribe({
      next: (me) => this.email.set(me.email),
      error: () => this.loadFailed.set(true),
    });
    this.loadArticles();
    // A failed read just leaves "Start session": the POST resumes an open session anyway.
    this.tests.openSession().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (id) => this.openSessionId.set(id),
      error: () => this.openSessionId.set(null),
    });
  }

  /** Starts a cross-library session (or gets the one still open) and moves to it (FR-009). */
  startSession(): void {
    this.sessionStarting.set(true);
    this.sessionError.set(null);
    this.tests
      .startSession()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (session) =>
          void this.router.navigateByUrl(`/tests/${session.id}`).then((navigated) => {
            // A navigation a guard rejects keeps the page: give the button back.
            if (!navigated) {
              this.sessionStarting.set(false);
            }
          }),
        error: (error: unknown) => {
          this.sessionStarting.set(false);
          this.sessionError.set(startSessionFailure(error).message);
        },
      });
  }

  /** Starts the article's test (or gets the one still open) and moves to it. */
  startTest(articleId: string): void {
    this.setStarting(articleId, true);
    this.setStartError(articleId, null);
    this.tests
      .start(articleId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (test) =>
          void this.router.navigateByUrl(`/tests/${test.id}`).then((navigated) => {
            // A navigation a guard rejects keeps the page: give the button back.
            if (!navigated) {
              this.setStarting(articleId, false);
            }
          }),
        error: (error: unknown) => {
          this.setStarting(articleId, false);
          const failure = startTestFailure(error);
          if (failure === 'not-found') {
            // The article is gone (or was never this account's): the list is out of date.
            this.loadArticles();
          } else {
            this.setStartError(articleId, failure.message);
          }
        },
      });
  }

  /** Excludes the article from cross-library sessions, or includes it again (FR-006); the row stays in place. */
  toggleExclusion(article: ArticleSummary): void {
    const excluded = !article.excluded;
    this.setToggling(article.id, true);
    this.setStartError(article.id, null);
    this.articles
      .setExcluded(article.id, excluded)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.setToggling(article.id, false);
          this.articleList.update((list) =>
            list === null ? list : list.map((row) => (row.id === article.id ? { ...row, excluded } : row)),
          );
          if (this.listing !== null && !this.listing.closed) {
            // A reload in flight may have read the list before this change: ask again, after it.
            this.loadArticles();
          }
        },
        error: (error: unknown) => {
          this.setToggling(article.id, false);
          const failure = exclusionFailure(error);
          if (failure === 'not-found' || failure === 'conflict') {
            // The article is gone or changed elsewhere: the list is out of date.
            this.loadArticles();
          } else {
            this.setStartError(article.id, failure.message);
          }
        },
      });
  }

  logout(): void {
    this.loggingOut.set(true);
    // Auth.logout never errors: the local tokens are gone either way.
    this.auth.logout().subscribe(() => void this.router.navigateByUrl('/login'));
  }

  /** One list request at a time: a newer reload cancels the older one, so a stale answer never lands last. */
  private loadArticles(): void {
    this.listing?.unsubscribe();
    this.articlesFailed.set(false);
    this.listing = this.articles.list().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (articles) => this.articleList.set(articles),
      error: () => this.articlesFailed.set(true),
    });
  }

  private setStarting(articleId: string, starting: boolean): void {
    this.starting.update((ids) => {
      const next = new Set(ids);
      if (starting) {
        next.add(articleId);
      } else {
        next.delete(articleId);
      }
      return next;
    });
  }

  private setToggling(articleId: string, toggling: boolean): void {
    this.toggling.update((ids) => {
      const next = new Set(ids);
      if (toggling) {
        next.add(articleId);
      } else {
        next.delete(articleId);
      }
      return next;
    });
  }

  private setStartError(articleId: string, message: string | null): void {
    this.startErrors.update((errors) => {
      const next = { ...errors };
      if (message === null) {
        delete next[articleId];
      } else {
        next[articleId] = message;
      }
      return next;
    });
  }
}
