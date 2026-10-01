import { Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';

/** The cross-library session card above the library list (FR-009): the page's one primary action. */
@Component({
  selector: 'app-session-card',
  imports: [RouterLink],
  templateUrl: './session-card.html',
  styleUrl: './session-card.css',
})
export class SessionCard {
  /** The account's unfinished session: continue it instead of starting a new one. */
  readonly openSessionId = input<string | null>(null);
  readonly starting = input(false);
  readonly error = input<string | null>(null);
  readonly startSession = output();
}
