import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';

import { Register, registrationErrorMessage } from './register';

const badRequest = (errors: Record<string, string[]>) =>
  new HttpErrorResponse({ status: 400, error: { errors } });

describe('registrationErrorMessage', () => {
  it.each([
    [{ DuplicateUserName: ['taken'] }, 'An account with this email already exists.'],
    [{ DuplicateUserName: ['taken'], DuplicateEmail: ['taken'] }, 'An account with this email already exists.'],
    [{ PasswordTooShort: ['short'] }, 'The password must be at least 12 characters long.'],
    [{ PasswordRequiresUniqueChars: ['x'] }, 'This password is not accepted. Choose a different one.'],
    [{ InvalidEmail: ['bad'] }, 'Enter a valid email address.'],
    [{ Unexpected: ['?'] }, 'Could not create the account. Try again.'],
  ])('maps %o', (errors, message) => {
    expect(registrationErrorMessage(badRequest(errors))).toBe(message);
  });

  it('falls back for non-400 errors', () => {
    expect(registrationErrorMessage(new HttpErrorResponse({ status: 500 }))).toBe(
      'Could not create the account. Try again.',
    );
  });
});

describe('Register', () => {
  let fixture: ComponentFixture<Register>;
  let httpTesting: HttpTestingController;
  let navigate: ReturnType<typeof vi.spyOn>;

  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [Register],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    httpTesting = TestBed.inject(HttpTestingController);
    navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    fixture = TestBed.createComponent(Register);
    await fixture.whenStable();
  });

  afterEach(() => {
    httpTesting.verify();
    vi.restoreAllMocks();
    localStorage.clear();
  });

  const el = () => fixture.nativeElement as HTMLElement;
  const button = () => el().querySelector<HTMLButtonElement>('button[type="submit"]');

  function fill(email: string, password: string): void {
    const [emailInput, passwordInput] = Array.from(el().querySelectorAll<HTMLInputElement>('input'));
    emailInput.value = email;
    emailInput.dispatchEvent(new Event('input'));
    passwordInput.value = password;
    passwordInput.dispatchEvent(new Event('input'));
  }

  async function submit(): Promise<void> {
    el().querySelector('form')?.dispatchEvent(new Event('submit'));
    await fixture.whenStable();
  }

  it('shows the 12-character hint', () => {
    expect(el().querySelector('.hint')?.textContent).toContain('At least 12 characters');
  });

  it('rejects a short password client-side', async () => {
    fill('me@example.test', 'elevenchars');
    await submit();

    httpTesting.expectNone('/api/auth/register');
    expect(el().querySelector('.field-error')?.textContent).toContain('at least 12 characters');
  });

  it('registers, logs in and goes to the library', async () => {
    fill('me@example.test', 'correct horse battery');
    await submit();

    const register = httpTesting.expectOne('/api/auth/register');
    expect(button()?.disabled).toBe(true);
    register.flush(null);
    httpTesting
      .expectOne('/api/auth/login')
      .flush({ tokenType: 'Bearer', accessToken: 'a', expiresIn: 3600, refreshToken: 'r' });
    await fixture.whenStable();

    expect(navigate).toHaveBeenCalledWith('/');
  });

  it('sends the user to log in when the account was created but the login after it failed', async () => {
    fill('me@example.test', 'correct horse battery');
    await submit();

    httpTesting.expectOne('/api/auth/register').flush(null);
    httpTesting.expectOne('/api/auth/login').flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(navigate).toHaveBeenCalledWith('/login?registered=1');
    expect(el().querySelector('[role="alert"]')).toBeNull();
  });

  it('shows the duplicate-email message', async () => {
    fill('me@example.test', 'correct horse battery');
    await submit();

    httpTesting
      .expectOne('/api/auth/register')
      .flush({ errors: { DuplicateUserName: ['taken'] } }, { status: 400, statusText: 'Bad Request' });
    await fixture.whenStable();

    expect(el().querySelector('[role="alert"]')?.textContent?.trim()).toBe(
      'An account with this email already exists.',
    );
    expect(button()?.disabled).toBe(false);
    expect(navigate).not.toHaveBeenCalled();
  });
});
