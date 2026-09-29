import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';

import { Auth, LoginAfterRegisterError } from '../auth/auth';

/** Matches the API's Identity option (length over composition rules). */
export const PASSWORD_MIN_LENGTH = 12;

/** Turns the API's ValidationProblem (keyed by Identity error code) into one readable message. */
export function registrationErrorMessage(error: unknown): string {
  const fallback = 'Could not create the account. Try again.';
  if (!(error instanceof HttpErrorResponse) || error.status !== 400) {
    return fallback;
  }
  const body: unknown = error.error;
  const errors =
    typeof body === 'object' && body !== null ? (body as Record<string, unknown>)['errors'] : undefined;
  const codes = typeof errors === 'object' && errors !== null ? Object.keys(errors) : [];

  if (codes.includes('DuplicateUserName') || codes.includes('DuplicateEmail')) {
    return 'An account with this email already exists.';
  }
  if (codes.includes('PasswordTooShort')) {
    return `The password must be at least ${PASSWORD_MIN_LENGTH} characters long.`;
  }
  if (codes.some((code) => code.startsWith('Password'))) {
    return 'This password is not accepted. Choose a different one.';
  }
  if (codes.includes('InvalidEmail') || codes.includes('InvalidUserName')) {
    return 'Enter a valid email address.';
  }
  return fallback;
}

@Component({
  selector: 'app-register',
  imports: [ReactiveFormsModule, RouterLink],
  templateUrl: './register.html',
  styleUrl: './register.css',
})
export class Register {
  private readonly auth = inject(Auth);
  private readonly router = inject(Router);

  protected readonly passwordMinLength = PASSWORD_MIN_LENGTH;

  protected readonly form = new FormGroup({
    email: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.email] }),
    password: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.minLength(PASSWORD_MIN_LENGTH)],
    }),
  });

  protected readonly pending = signal(false);
  protected readonly error = signal<string | null>(null);

  submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    const { email, password } = this.form.getRawValue();
    this.pending.set(true);
    this.error.set(null);
    this.auth.register(email, password).subscribe({
      next: () => void this.router.navigateByUrl('/'),
      error: (error: unknown) => {
        // The account exists: retrying here would only say "already exists", so send the user to log in.
        if (error instanceof LoginAfterRegisterError) {
          void this.router.navigateByUrl('/login?registered=1');
          return;
        }
        this.pending.set(false);
        this.error.set(registrationErrorMessage(error));
      },
    });
  }
}
