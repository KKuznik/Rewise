import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';

import { Login } from './login';

describe('Login', () => {
  let fixture: ComponentFixture<Login>;
  let httpTesting: HttpTestingController;
  let navigate: ReturnType<typeof vi.spyOn>;

  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [Login],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    httpTesting = TestBed.inject(HttpTestingController);
    navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    fixture = TestBed.createComponent(Login);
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

  it('does not call the API when the form is invalid', async () => {
    fill('not-an-email', '');
    await submit();

    httpTesting.expectNone('/api/auth/login');
    expect(el().querySelectorAll('.field-error')).toHaveLength(2);
  });

  it('disables submit while pending and goes to the library on success', async () => {
    fill('me@example.test', 'correct horse battery');
    await submit();

    const req = httpTesting.expectOne('/api/auth/login');
    expect(req.request.body).toEqual({ email: 'me@example.test', password: 'correct horse battery' });
    expect(button()?.disabled).toBe(true);

    req.flush({ tokenType: 'Bearer', accessToken: 'a', expiresIn: 3600, refreshToken: 'r' });
    await fixture.whenStable();

    expect(navigate).toHaveBeenCalledWith('/');
  });

  it('shows a generic error on 401 and re-enables submit', async () => {
    fill('me@example.test', 'wrong password');
    await submit();

    httpTesting
      .expectOne('/api/auth/login')
      .flush({ detail: 'Invalid email or password.' }, { status: 401, statusText: 'Unauthorized' });
    await fixture.whenStable();

    expect(el().querySelector('[role="alert"]')?.textContent?.trim()).toBe('Invalid email or password.');
    expect(button()?.disabled).toBe(false);
    expect(navigate).not.toHaveBeenCalled();
  });

  it('links to register', () => {
    expect(el().querySelector('a')?.getAttribute('href')).toBe('/register');
  });
});

describe('Login after a registration whose automatic login failed', () => {
  async function render(queryParams: Record<string, string>): Promise<HTMLElement> {
    await TestBed.configureTestingModule({
      imports: [Login],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(queryParams) } } },
      ],
    }).compileComponents();
    const fixture = TestBed.createComponent(Login);
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  it('says the account was created', async () => {
    const el = await render({ registered: '1' });

    expect(el.querySelector('[role="status"]')?.textContent).toContain('Your account was created');
  });

  it('shows no notice on a plain visit', async () => {
    const el = await render({});

    expect(el.querySelector('[role="status"]')).toBeNull();
  });
});
