import { DatePipe } from '@angular/common';
import { Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';

import { ArticleStatus, ArticleSummary } from '../articles/articles';

export const STATUS_LABELS: Record<ArticleStatus, string> = {
  Queued: 'Waiting in queue',
  Generating: 'Generating questions',
  Ready: 'Ready',
  Failed: 'Generation failed',
};

/** One article of the library list: information on the left, its actions on the right (below it on a phone). */
@Component({
  selector: 'app-article-row',
  imports: [DatePipe, RouterLink],
  template: `
    @let row = article();
    <div class="article-info">
      <div class="article-heading">
        <a class="article-title" [routerLink]="['/articles', row.id]">{{ row.title }}</a>
        <span
          class="article-status badge"
          [class.badge-success]="row.status === 'Ready'"
          [class.badge-destructive]="row.status === 'Failed'"
          [class.badge-muted]="row.status === 'Queued' || row.status === 'Generating'"
          [attr.data-status]="row.status"
          >{{ statusLabels[row.status] }}</span
        >
        @if (row.excluded) {
          <span class="excluded badge badge-warning">Excluded from sessions</span>
        }
      </div>
      @if (row.status === 'Ready') {
        <div class="article-meta">
          <span class="question-count">
            {{ row.questionCount }} {{ row.questionCount === 1 ? 'question' : 'questions' }}
          </span>
          @if (row.lastCompletedTest; as last) {
            <span class="last-test">
              Last test: {{ last.correctCount }} correct, {{ last.incorrectCount }} incorrect ·
              {{ last.completedAt | date }}{{ last.isPostAdd ? ' (post-add)' : '' }}
            </span>
          } @else {
            <span class="last-test">Not tested yet</span>
          }
        </div>
      }
    </div>
    @if (row.status === 'Ready') {
      <div class="article-actions">
        @if (row.openTestId; as testId) {
          <a class="test-link btn" [routerLink]="['/tests', testId]">Continue test</a>
        } @else {
          <button type="button" class="start-test" (click)="startTest.emit()" [disabled]="starting()">
            {{ starting() ? 'Starting…' : 'Start test' }}
          </button>
        }
        <button type="button" class="toggle-exclusion btn-ghost" (click)="toggleExclusion.emit()" [disabled]="toggling()">
          @if (toggling()) {
            Saving…
          } @else {
            {{ row.excluded ? 'Include in sessions' : 'Exclude from sessions' }}
          }
        </button>
      </div>
      @if (error(); as message) {
        <p class="form-error" role="alert">{{ message }}</p>
      }
    }
  `,
  styles: `
    :host {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: var(--space-3) var(--space-4);
    }

    .article-info {
      flex: 1 1 22rem;
      min-width: 0;
    }

    .article-heading {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--space-2);
    }

    .article-title {
      font-weight: 600;
      overflow-wrap: anywhere;
    }

    .article-meta {
      display: flex;
      flex-wrap: wrap;
      gap: var(--space-1) var(--space-4);
      margin-top: var(--space-1);
      color: var(--muted-foreground);
      font-size: var(--text-sm);
    }

    .article-actions {
      display: flex;
      flex-wrap: wrap;
      gap: var(--space-2);
    }

    .form-error {
      flex-basis: 100%;
    }
  `,
})
export class ArticleRow {
  readonly article = input.required<ArticleSummary>();
  /** Its test is starting: only this row's start button waits. */
  readonly starting = input(false);
  /** Its exclusion is being saved: only this row's toggle waits. */
  readonly toggling = input(false);
  /** The latest failed start or exclusion change of this article; a missing map entry arrives as undefined. */
  readonly error = input<string | null | undefined>(null);
  readonly startTest = output();
  readonly toggleExclusion = output();

  protected readonly statusLabels = STATUS_LABELS;
}
