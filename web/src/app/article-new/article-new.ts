import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { AbstractControl, FormControl, FormGroup, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';

import { ARTICLE_LIMITS, Articles, isApiKeyRequired } from '../articles/articles';
import { ApiKeys } from '../settings/api-key';

interface FieldErrors {
  title?: string;
  content?: string;
}

/** The API trims the content before it checks the length, so the form counts the same way. */
function trimmedLength(min: number, max: number) {
  return (control: AbstractControl<string>): ValidationErrors | null => {
    const length = control.value.trim().length;
    return length >= min && length <= max ? null : { trimmedLength: { min, max, actual: length } };
  };
}

/** The first message per field from the API's ValidationProblem (`errors.title`, `errors.content`). */
export function articleFieldErrors(error: HttpErrorResponse): FieldErrors {
  const body: unknown = error.error;
  const errors =
    typeof body === 'object' && body !== null ? (body as Record<string, unknown>)['errors'] : undefined;
  if (typeof errors !== 'object' || errors === null) {
    return {};
  }
  const first = (key: string): string | undefined => {
    const messages = (errors as Record<string, unknown>)[key];
    return Array.isArray(messages) && typeof messages[0] === 'string' ? messages[0] : undefined;
  };
  return { title: first('title'), content: first('content') };
}

@Component({
  selector: 'app-article-new',
  imports: [ReactiveFormsModule, RouterLink],
  templateUrl: './article-new.html',
  styleUrl: './article-new.css',
})
export class ArticleNew implements OnInit {
  private readonly articles = inject(Articles);
  private readonly apiKeys = inject(ApiKeys);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly limits = ARTICLE_LIMITS;

  protected readonly form = new FormGroup({
    title: new FormControl('', {
      nonNullable: true,
      validators: [Validators.maxLength(ARTICLE_LIMITS.maxTitleLength)],
    }),
    content: new FormControl('', {
      nonNullable: true,
      validators: [
        Validators.required,
        trimmedLength(ARTICLE_LIMITS.minContentLength, ARTICLE_LIMITS.maxContentLength),
      ],
    }),
  });

  private readonly content = toSignal(this.form.controls.content.valueChanges, { initialValue: '' });
  protected readonly contentLength = computed(() => this.content().trim().length);

  protected readonly pending = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly fieldErrors = signal<FieldErrors>({});
  /** The account has no OpenAI API key while the generator needs one: a hint above the form, which stays usable. */
  protected readonly keyMissing = signal(false);
  /** The API refused the article for want of a key (409 api-key-required); the pasted text stays in the form. */
  protected readonly keyRequired = signal(false);

  ngOnInit(): void {
    this.apiKeys
      .status()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (status) => this.keyMissing.set(status.required && !status.configured),
        // Only a hint: without it the 409 on submit still says what is missing.
        error: () => this.keyMissing.set(false),
      });
  }

  submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    const { title, content } = this.form.getRawValue();
    this.pending.set(true);
    this.error.set(null);
    this.fieldErrors.set({});
    this.keyRequired.set(false);
    this.articles.add(title, content).subscribe({
      next: (id) => void this.router.navigateByUrl(`/articles/${id}`),
      error: (error: unknown) => {
        this.pending.set(false);
        if (error instanceof HttpErrorResponse && error.status === 400) {
          const fields = articleFieldErrors(error);
          this.fieldErrors.set(fields);
          if (!fields.title && !fields.content) {
            this.error.set('The article was not accepted. Check the fields and try again.');
          }
        } else if (isApiKeyRequired(error)) {
          this.keyRequired.set(true);
        } else if (error instanceof HttpErrorResponse && error.status === 429) {
          this.error.set('You have reached the daily limit for generating questions. Try again later.');
        } else {
          this.error.set('Could not add the article. Try again.');
        }
      },
    });
  }
}
