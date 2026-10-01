import { Injectable, Signal, signal } from '@angular/core';

export type ThemeChoice = 'light' | 'dark' | 'system';

/**
 * The one localStorage key that holds the theme choice.
 * Duplicated in the inline script in src/index.html (it runs before the bundle and cannot
 * import this file) — change both together.
 */
export const THEME_STORAGE_KEY = 'rewise.theme';

const DEFAULT_THEME: ThemeChoice = 'light';

function isThemeChoice(value: unknown): value is ThemeChoice {
  return value === 'light' || value === 'dark' || value === 'system';
}

/** Any storage failure (blocked, private mode) reads as "nothing stored". */
function readStoredChoice(): ThemeChoice | null {
  try {
    const stored = localStorage.getItem(THEME_STORAGE_KEY);
    return isThemeChoice(stored) ? stored : null;
  } catch {
    return null;
  }
}

/**
 * The starting choice: the data-theme the index.html script already put on <html>,
 * then the stored value, then light. Invalid values at either step are ignored.
 */
function initialChoice(): ThemeChoice {
  const applied = document.documentElement.dataset['theme'];
  if (isThemeChoice(applied)) {
    return applied;
  }
  return readStoredChoice() ?? DEFAULT_THEME;
}

/** The single owner of the theme state in the frontend. */
@Injectable({
  providedIn: 'root',
})
export class Theme {
  private readonly current = signal<ThemeChoice>(initialChoice());

  readonly choice: Signal<ThemeChoice> = this.current.asReadonly();

  constructor() {
    document.documentElement.dataset['theme'] = this.current();
  }

  set(choice: ThemeChoice): void {
    this.current.set(choice);
    document.documentElement.dataset['theme'] = choice;
    try {
      localStorage.setItem(THEME_STORAGE_KEY, choice);
    } catch {
      // Storage unavailable: the choice lives for this page load only.
    }
  }
}
