import { Component, inject } from '@angular/core';

import { Theme, ThemeChoice } from './theme';

interface ThemeOption {
  value: ThemeChoice;
  label: string;
}

/** Light / Dark / System picker for the shell header. */
@Component({
  selector: 'app-theme-toggle',
  templateUrl: './theme-toggle.html',
  styleUrl: './theme-toggle.css',
})
export class ThemeToggle {
  protected readonly theme = inject(Theme);

  protected readonly options: readonly ThemeOption[] = [
    { value: 'light', label: 'Light' },
    { value: 'dark', label: 'Dark' },
    { value: 'system', label: 'System' },
  ];

  protected onChange(event: Event): void {
    const target = event.target;
    if (!(target instanceof HTMLSelectElement)) {
      return;
    }
    const choice = this.options.find((option) => option.value === target.value);
    if (choice) {
      this.theme.set(choice.value);
    }
  }
}
