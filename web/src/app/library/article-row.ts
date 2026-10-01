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
  templateUrl: './article-row.html',
  styleUrl: './article-row.css',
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
