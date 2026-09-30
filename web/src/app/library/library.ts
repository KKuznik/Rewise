import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { timeout } from 'rxjs';

import { ArticleStatus, ArticleSummary, Articles } from '../articles/articles';
import { API_TIMEOUT_MS, Auth } from '../auth/auth';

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
  imports: [RouterLink],
  templateUrl: './library.html',
  styleUrl: './library.css',
})
export class Library implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(Auth);
  private readonly articles = inject(Articles);
  private readonly router = inject(Router);

  protected readonly email = signal<string | null>(null);
  protected readonly loadFailed = signal(false);
  protected readonly loggingOut = signal(false);
  /** Null until the list has loaded. */
  protected readonly articleList = signal<ArticleSummary[] | null>(null);
  protected readonly articlesFailed = signal(false);
  protected readonly statusLabels = STATUS_LABELS;

  ngOnInit(): void {
    this.http.get<Me>('/api/me').pipe(timeout(API_TIMEOUT_MS)).subscribe({
      next: (me) => this.email.set(me.email),
      error: () => this.loadFailed.set(true),
    });
    this.articles.list().subscribe({
      next: (articles) => this.articleList.set(articles),
      error: () => this.articlesFailed.set(true),
    });
  }

  logout(): void {
    this.loggingOut.set(true);
    // Auth.logout never errors: the local tokens are gone either way.
    this.auth.logout().subscribe(() => void this.router.navigateByUrl('/login'));
  }
}
