import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterOutlet } from '@angular/router';

import { Health } from './health/health';

export type ApiState = 'checking' | 'ok' | 'unreachable';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet],
  templateUrl: './app.html',
  styleUrl: './app.css',
})
export class App implements OnInit {
  private readonly health = inject(Health);

  protected readonly apiState = signal<ApiState>('checking');

  ngOnInit(): void {
    this.health.check().subscribe((status) => this.apiState.set(status));
  }
}
