import { DatePipe } from '@angular/common';
import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';

import { ApiKeyStatus, ApiKeys, apiKeyFailure } from './api-key';

@Component({
  selector: 'app-settings',
  imports: [DatePipe, ReactiveFormsModule, RouterLink],
  templateUrl: './settings.html',
  styleUrl: './settings.css',
})
export class Settings implements OnInit {
  private readonly apiKeys = inject(ApiKeys);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly form = new FormGroup({
    apiKey: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
  });
  private readonly apiKey = this.form.controls.apiKey;

  protected readonly status = signal<ApiKeyStatus | null>(null);
  protected readonly loadFailed = signal(false);
  protected readonly saving = signal(false);
  protected readonly saveError = signal<string | null>(null);
  protected readonly fieldError = signal<string | null>(null);
  protected readonly saved = signal(false);
  /** "Remove key" asks once more in the same place instead of window.confirm. */
  protected readonly confirmingRemove = signal(false);
  protected readonly removing = signal(false);
  protected readonly removeError = signal<string | null>(null);

  ngOnInit(): void {
    this.load();
  }

  save(): void {
    if (this.apiKey.invalid || this.apiKey.value.trim() === '') {
      this.apiKey.markAsTouched();
      this.fieldError.set('Paste your OpenAI API key.');
      return;
    }
    this.saving.set(true);
    this.saved.set(false);
    this.saveError.set(null);
    this.fieldError.set(null);
    this.apiKeys
      .save(this.apiKey.value)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.saving.set(false);
          this.saved.set(true);
          // The key never comes back: the field is emptied and the status shows only its last four characters.
          this.apiKey.reset();
          this.load();
        },
        error: (error: unknown) => {
          this.saving.set(false);
          const failure = apiKeyFailure(error);
          if ('field' in failure) {
            this.fieldError.set(failure.field);
          } else {
            this.saveError.set(failure.message);
          }
        },
      });
  }

  /** The first click asks for confirmation, the second one removes the key. */
  remove(): void {
    if (!this.confirmingRemove()) {
      this.confirmingRemove.set(true);
      this.removeError.set(null);
      return;
    }
    this.removing.set(true);
    this.removeError.set(null);
    this.apiKeys
      .remove()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.removing.set(false);
          this.confirmingRemove.set(false);
          this.saved.set(false);
          this.load();
        },
        error: () => {
          this.removing.set(false);
          this.removeError.set('Could not remove the key. Try again.');
        },
      });
  }

  cancelRemove(): void {
    this.confirmingRemove.set(false);
  }

  private load(): void {
    this.loadFailed.set(false);
    this.apiKeys
      .status()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (status) => this.status.set(status),
        error: () => this.loadFailed.set(true),
      });
  }
}
