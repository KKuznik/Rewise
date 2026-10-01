import { Component, OnInit, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';

import { ArticleSummary } from '../articles/articles';
import { ArticleRow } from '../library/article-row';
import { SessionCard } from '../library/session-card';
import { Theme, ThemeChoice } from '../theme/theme';

interface RowExample {
  article: ArticleSummary;
  starting?: boolean;
  toggling?: boolean;
  error?: string;
}

const CREATED_AT = '2026-09-30T08:00:00Z';

function article(id: string, title: string, overrides: Partial<ArticleSummary> = {}): ArticleSummary {
  return {
    id,
    title,
    status: 'Ready',
    createdAt: CREATED_AT,
    questionCount: 8,
    excluded: false,
    openTestId: null,
    lastCompletedTest: null,
    ...overrides,
  };
}

function isThemeChoice(value: string | null): value is ThemeChoice {
  return value === 'light' || value === 'dark' || value === 'system';
}

/**
 * Development-only page with every state of the design-system primitives and library components,
 * on hard-coded data (no API, no login). Its route exists only when ngDevMode is on (app.routes.ts).
 * `?theme=light|dark|system` applies a theme on load, for headless screenshots.
 */
@Component({
  selector: 'app-kitchen-sink',
  imports: [ArticleRow, SessionCard],
  templateUrl: './kitchen-sink.html',
  styleUrl: './kitchen-sink.css',
})
export class KitchenSink implements OnInit {
  private readonly route = inject(ActivatedRoute);
  private readonly theme = inject(Theme);

  protected readonly rows: readonly RowExample[] = [
    { article: article('queued', 'Queued article', { status: 'Queued', questionCount: 0 }) },
    {
      article: article('generating', 'Generating article', { status: 'Generating', questionCount: 0 }),
    },
    { article: article('failed', 'Failed article', { status: 'Failed', questionCount: 0 }) },
    { article: article('untested', 'Ready, not tested yet') },
    {
      article: article('post-add', 'Ready, last test was the post-add one', {
        lastCompletedTest: {
          id: 'test-post-add',
          completedAt: CREATED_AT,
          isPostAdd: true,
          correctCount: 6,
          incorrectCount: 2,
        },
      }),
    },
    {
      article: article('open-test', 'Ready, with an unfinished test', { openTestId: 'test-open' }),
    },
    {
      article: article('excluded', 'Ready, excluded from sessions', { excluded: true }),
    },
    { article: article('starting', 'Test starting'), starting: true },
    { article: article('toggling', 'Exclusion being saved'), toggling: true },
    {
      article: article('error', 'Last action failed'),
      error: 'Could not update the article. Try again.',
    },
  ];

  /**
   * `?theme=` lets a headless browser screenshot a theme it cannot pick by hand. It goes through
   * Theme.set like the header select, so the choice is also stored and stays after the visit.
   */
  ngOnInit(): void {
    const requested = this.route.snapshot.queryParamMap.get('theme');
    if (isThemeChoice(requested)) {
      this.theme.set(requested);
    }
  }
}
