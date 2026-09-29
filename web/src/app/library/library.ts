import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { timeout } from 'rxjs';

import { API_TIMEOUT_MS, Auth } from '../auth/auth';

interface Me {
  email: string;
}

@Component({
  selector: 'app-library',
  templateUrl: './library.html',
  styleUrl: './library.css',
})
export class Library implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(Auth);
  private readonly router = inject(Router);

  protected readonly email = signal<string | null>(null);
  protected readonly loadFailed = signal(false);
  protected readonly loggingOut = signal(false);

  ngOnInit(): void {
    this.http.get<Me>('/api/me').pipe(timeout(API_TIMEOUT_MS)).subscribe({
      next: (me) => this.email.set(me.email),
      error: () => this.loadFailed.set(true),
    });
  }

  logout(): void {
    this.loggingOut.set(true);
    // Auth.logout never errors: the local tokens are gone either way.
    this.auth.logout().subscribe(() => void this.router.navigateByUrl('/login'));
  }
}
