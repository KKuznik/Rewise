import { Component, OnInit, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterOutlet } from '@angular/router';

import { Auth } from './auth/auth';
import { Health } from './health/health';
import { ThemeToggle } from './theme/theme-toggle';

export type ApiState = 'checking' | 'ok' | 'unreachable';

@Component({
  selector: 'app-root',
  imports: [RouterLink, RouterOutlet, ThemeToggle],
  templateUrl: './app.html',
  styleUrl: './app.css',
})
export class App implements OnInit {
  private readonly health = inject(Health);
  private readonly router = inject(Router);
  protected readonly auth = inject(Auth);

  protected readonly apiState = signal<ApiState>('checking');
  protected readonly loggingOut = signal(false);

  ngOnInit(): void {
    this.health.check().subscribe((status) => this.apiState.set(status));
  }

  logout(): void {
    this.loggingOut.set(true);
    // Auth.logout never errors: the local tokens are gone either way.
    this.auth.logout().subscribe(() => {
      // The button is hidden once logged out; reset it for the next session.
      this.loggingOut.set(false);
      void this.router.navigateByUrl('/login');
    });
  }
}
