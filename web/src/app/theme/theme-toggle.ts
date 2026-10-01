import { Component, inject } from '@angular/core';

import { Theme, ThemeChoice } from './theme';

interface ThemeOption {
  value: ThemeChoice;
  label: string;
}

/** Light / Dark / System picker for the shell header. */
@Component({
  selector: 'app-theme-toggle',
  template: `
    <label class="theme-toggle">
      <span class="visually-hidden">Theme</span>
      <select (change)="onChange($event)">
        @for (option of options; track option.value) {
          <option [value]="option.value" [selected]="option.value === theme.choice()">
            {{ option.label }}
          </option>
        }
      </select>
    </label>
  `,
  styles: `
    .theme-toggle select {
      font-size: var(--text-sm);
      padding: var(--space-1) var(--space-2);
    }
  `,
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
