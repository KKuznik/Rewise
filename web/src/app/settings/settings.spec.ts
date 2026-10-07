import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';

import { apiKeyStatusEmpty, apiKeyStatusSet } from '../../testing/contract';
import { ApiKeyStatus } from './api-key';
import { Settings } from './settings';

const URL = '/api/settings/api-key';

describe('Settings', () => {
  let fixture: ComponentFixture<Settings>;
  let httpTesting: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Settings],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    httpTesting = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(Settings);
    await fixture.whenStable();
  });

  afterEach(() => {
    httpTesting.verify();
  });

  const el = () => fixture.nativeElement as HTMLElement;
  const text = (node: Element | null | undefined) => node?.textContent?.replace(/\s+/g, ' ').trim();
  const keyStatus = () => text(el().querySelector('.key-status'));
  const input = () => el().querySelector<HTMLInputElement>('input');
  const saveButton = () => el().querySelector<HTMLButtonElement>('button.save-key');
  const removeButton = () => el().querySelector<HTMLButtonElement>('button.remove-key');
  const alerts = () => Array.from(el().querySelectorAll('[role="alert"]')).map((node) => text(node));

  async function load(status: ApiKeyStatus): Promise<void> {
    const req = httpTesting.expectOne(URL);
    expect(req.request.method).toBe('GET');
    req.flush(status);
    await fixture.whenStable();
  }

  async function type(value: string): Promise<void> {
    const field = input();
    if (!field) {
      throw new Error('key field missing');
    }
    field.value = value;
    field.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  }

  async function submit(): Promise<void> {
    el().querySelector('form')?.dispatchEvent(new Event('submit'));
    await fixture.whenStable();
  }

  /** Types a key, submits it and returns the pending PUT. */
  async function save(value: string) {
    await type(value);
    await submit();
    const req = httpTesting.expectOne((request) => request.url === URL && request.method === 'PUT');
    expect(req.request.body).toEqual({ apiKey: value });
    return req;
  }

  it('shows "Not set" without a key and no remove button', async () => {
    await load(apiKeyStatusEmpty());

    expect(keyStatus()).toBe('Not set');
    expect(removeButton()).toBeNull();
  });

  it('shows the masked key and its date', async () => {
    await load(apiKeyStatusSet());

    expect(keyStatus()).toBe('sk-…abcd · saved Oct 3, 2026');
    expect(text(removeButton())).toBe('Remove key');
  });

  it('keeps the key field private', async () => {
    await load(apiKeyStatusEmpty());

    const field = input();
    expect(field?.type).toBe('password');
    // Not a site password: browsers ignore autocomplete="off" on a password field, password managers need their own opt-outs.
    expect(field?.getAttribute('autocomplete')).toBe('new-password');
    expect(field?.getAttribute('data-lpignore')).toBe('true');
    expect(field?.hasAttribute('data-1p-ignore')).toBe(true);
    expect(field?.getAttribute('spellcheck')).toBe('false');
    expect(text(el().querySelector(`#${field?.getAttribute('aria-describedby') ?? ''}`))).toContain(
      'Used only to generate questions for this account',
    );
  });

  it('does not call the API for an empty key', async () => {
    await load(apiKeyStatusEmpty());

    await submit();

    httpTesting.expectNone((request) => request.method === 'PUT');
    expect(text(el().querySelector('.field-error'))).toBe('Paste your OpenAI API key.');
  });

  it('saves the key, disables the button while checking, clears the field and reloads the status', async () => {
    await load(apiKeyStatusEmpty());

    const req = await save('sk-new-key');
    expect(saveButton()?.disabled).toBe(true);
    expect(text(saveButton())).toBe('Checking…');

    req.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();
    await load(apiKeyStatusSet());

    expect(input()?.value).toBe('');
    expect(keyStatus()).toBe('sk-…abcd · saved Oct 3, 2026');
    expect(saveButton()?.disabled).toBe(false);
    expect(text(saveButton())).toBe('Save key');
  });

  it('shows the field message from a 400 and keeps the key in the field', async () => {
    await load(apiKeyStatusEmpty());

    const req = await save('sk-invalid');
    req.flush(
      { errors: { apiKey: ['OpenAI did not accept this key.'] } },
      { status: 400, statusText: 'Bad Request' },
    );
    await fixture.whenStable();

    expect(text(el().querySelector('.field-error'))).toBe('OpenAI did not accept this key.');
    expect(input()?.value).toBe('sk-invalid');
    expect(saveButton()?.disabled).toBe(false);
    httpTesting.expectNone(URL);
  });

  it('shows the attempt limit on 429', async () => {
    await load(apiKeyStatusEmpty());

    const req = await save('sk-key');
    req.flush({ detail: 'Too many attempts to save an API key. Try again in an hour.' }, { status: 429, statusText: 'Too Many Requests' });
    await fixture.whenStable();

    expect(alerts()).toEqual(['Too many attempts. Try again in an hour.']);
  });

  it('shows that OpenAI could not be reached on 503', async () => {
    await load(apiKeyStatusEmpty());

    const req = await save('sk-key');
    req.flush({ detail: 'Could not reach OpenAI to check the key. Try again.' }, { status: 503, statusText: 'Service Unavailable' });
    await fixture.whenStable();

    expect(alerts()).toEqual(['Could not reach OpenAI to check the key. Try again.']);
    expect(saveButton()?.disabled).toBe(false);
  });

  it('asks again before removing the key, and does nothing on cancel', async () => {
    await load(apiKeyStatusSet());

    removeButton()?.click();
    await fixture.whenStable();

    httpTesting.expectNone((request) => request.method === 'DELETE');
    expect(text(removeButton())).toBe('Click again to remove');

    el().querySelector<HTMLButtonElement>('button.cancel-remove')?.click();
    await fixture.whenStable();

    expect(text(removeButton())).toBe('Remove key');
    httpTesting.expectNone((request) => request.method === 'DELETE');
  });

  it('removes the key on the second click and shows "Not set"', async () => {
    await load(apiKeyStatusSet());

    removeButton()?.click();
    await fixture.whenStable();
    removeButton()?.click();
    await fixture.whenStable();

    const req = httpTesting.expectOne((request) => request.url === URL && request.method === 'DELETE');
    expect(removeButton()?.disabled).toBe(true);
    req.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();
    await load(apiKeyStatusEmpty());

    expect(keyStatus()).toBe('Not set');
    expect(removeButton()).toBeNull();
  });

  it('shows an error when the removal fails and gives the button back', async () => {
    await load(apiKeyStatusSet());

    removeButton()?.click();
    await fixture.whenStable();
    removeButton()?.click();
    await fixture.whenStable();
    httpTesting
      .expectOne((request) => request.method === 'DELETE')
      .flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(alerts()).toEqual(['Could not remove the key. Try again.']);
    expect(removeButton()?.disabled).toBe(false);
  });

  it('says when the status cannot be loaded', async () => {
    httpTesting.expectOne(URL).flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(alerts()).toEqual(['Could not load the key status. Reload the page to try again.']);
  });
});
