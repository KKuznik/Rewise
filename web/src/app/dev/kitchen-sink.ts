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
  template: `
    <h2>Kitchen sink</h2>
    <p class="hint">Every state on hard-coded data. Switch the theme in the header.</p>

    <section>
      <h3>Buttons</h3>
      <div class="row">
        <!-- Dev-only page: autofocus shows the focus ring on screenshots. -->
        <!-- eslint-disable-next-line @angular-eslint/template/no-autofocus -->
        <button type="button" autofocus>Default (focused)</button>
        <button type="button" class="btn-primary">Primary</button>
        <button type="button" class="btn-ghost">Ghost</button>
        <a class="btn" href="#buttons">Link as button</a>
        <a class="btn btn-primary" href="#buttons">Primary link</a>
      </div>
      <div class="row">
        <button type="button" disabled>Default disabled</button>
        <button type="button" class="btn-primary" disabled>Primary disabled</button>
        <button type="button" class="btn-ghost" disabled>Ghost disabled</button>
      </div>
      <p class="hint">Hover: default and ghost take the accent background; primary fades to 90%.</p>
    </section>

    <section>
      <h3>Badges</h3>
      <div class="row">
        <span class="badge badge-success">Ready</span>
        <span class="badge badge-warning">Excluded from sessions</span>
        <span class="badge badge-destructive">Generation failed</span>
        <span class="badge badge-muted">Waiting in queue</span>
      </div>
    </section>

    <section>
      <h3>Text and form</h3>
      <p class="hint">A hint: secondary, muted text.</p>
      <p class="form-error" role="alert">A form error: something went wrong.</p>
      <div class="form">
        <label>
          Email
          <input type="email" value="not-an-email" aria-invalid="true" />
        </label>
        <p class="field-error">Enter a valid email address.</p>
      </div>
    </section>

    <section>
      <h3>Session card</h3>
      <div class="stack">
        <app-session-card />
        <app-session-card [starting]="true" />
        <app-session-card openSessionId="00000000-0000-0000-0000-000000000001" />
        <app-session-card
          error="You need 10 questions for a session; your library has 4. Add more articles or finish their first tests."
        />
      </div>
    </section>

    <section>
      <h3>Article rows</h3>
      <ul class="articles">
        @for (example of rows; track example.article.id) {
          <li class="card">
            <app-article-row
              [article]="example.article"
              [starting]="example.starting ?? false"
              [toggling]="example.toggling ?? false"
              [error]="example.error ?? null"
            />
          </li>
        }
      </ul>
    </section>

    <section>
      <h3>Loading</h3>
      <div class="stack" role="status">
        <span class="visually-hidden">Loading your articles…</span>
        @for (placeholder of [1, 2]; track placeholder) {
          <div class="card stack" aria-hidden="true">
            <div class="skeleton skeleton-title"></div>
            <div class="skeleton skeleton-meta"></div>
          </div>
        }
      </div>
    </section>

    <section>
      <h3>Empty library</h3>
      <p class="empty">No articles yet</p>
      <p class="hint">Paste an article you have just read to get your first questions.</p>
    </section>
  `,
  styles: `
    section {
      margin-top: var(--space-8);
    }

    .row {
      display: flex;
      flex-wrap: wrap;
      gap: var(--space-2);
      margin-bottom: var(--space-3);
    }

    .stack,
    .articles {
      display: flex;
      flex-direction: column;
      gap: var(--space-3);
    }

    .articles {
      margin: 0;
      padding: 0;
      list-style: none;
    }

    input[aria-invalid='true'] {
      border-color: var(--destructive);
    }

    .skeleton-title {
      width: min(16rem, 70%);
      height: 1.5rem;
    }

    .skeleton-meta {
      width: min(22rem, 90%);
      height: 1.25rem;
    }

    .empty {
      margin: 0 0 var(--space-1);
      font-weight: 500;
    }
  `,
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

  ngOnInit(): void {
    const requested = this.route.snapshot.queryParamMap.get('theme');
    if (isThemeChoice(requested)) {
      this.theme.set(requested);
    }
  }
}
