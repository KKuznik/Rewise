import { Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';

/** The cross-library session card above the library list (FR-009): the page's one primary action. */
@Component({
  selector: 'app-session-card',
  imports: [RouterLink],
  template: `
    <section class="card session-card">
      <div class="session-text">
        <h3>Cross-library session</h3>
        <p class="hint">A mix of questions from your whole library, weighted toward the ones you get wrong.</p>
      </div>
      @if (openSessionId(); as sessionId) {
        <a class="session-link btn btn-primary" [routerLink]="['/tests', sessionId]">Continue session</a>
      } @else {
        <button type="button" class="start-session btn-primary" (click)="startSession.emit()" [disabled]="starting()">
          {{ starting() ? 'Starting…' : 'Start session' }}
        </button>
      }
      @if (error(); as message) {
        <p class="form-error" role="alert">{{ message }}</p>
      }
    </section>
  `,
  styles: `
    .session-card {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: var(--space-3) var(--space-4);
    }

    .session-text {
      flex: 1 1 18rem;
      min-width: 0;
    }

    .session-text h3 {
      margin: 0 0 var(--space-1);
    }

    .session-card .form-error {
      flex-basis: 100%;
    }
  `,
})
export class SessionCard {
  /** The account's unfinished session: continue it instead of starting a new one. */
  readonly openSessionId = input<string | null>(null);
  readonly starting = input(false);
  readonly error = input<string | null>(null);
  readonly startSession = output();
}
