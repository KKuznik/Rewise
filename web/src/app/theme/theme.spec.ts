import { TestBed } from '@angular/core/testing';

import { THEME_STORAGE_KEY, Theme } from './theme';

describe('Theme', () => {
  function setup(): Theme {
    TestBed.configureTestingModule({});
    return TestBed.inject(Theme);
  }

  function appliedTheme(): string | undefined {
    return document.documentElement.dataset['theme'];
  }

  function clean(): void {
    localStorage.clear();
    delete document.documentElement.dataset['theme'];
  }

  beforeEach(clean);

  afterEach(() => {
    vi.restoreAllMocks();
    clean();
  });

  it('defaults to light without writing to storage', () => {
    const theme = setup();

    expect(theme.choice()).toBe('light');
    expect(appliedTheme()).toBe('light');
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBeNull();
  });

  it('starts from the data-theme already set on <html>', () => {
    document.documentElement.dataset['theme'] = 'system';
    const theme = setup();

    expect(theme.choice()).toBe('system');
  });

  it('falls back to the stored value when <html> has no data-theme', () => {
    localStorage.setItem(THEME_STORAGE_KEY, 'dark');
    const theme = setup();

    expect(theme.choice()).toBe('dark');
    expect(appliedTheme()).toBe('dark');
  });

  it('treats an invalid stored value as light', () => {
    localStorage.setItem(THEME_STORAGE_KEY, 'purple');
    const theme = setup();

    expect(theme.choice()).toBe('light');
    expect(appliedTheme()).toBe('light');
  });

  it('treats an invalid data-theme as absent', () => {
    document.documentElement.dataset['theme'] = 'purple';
    const theme = setup();

    expect(theme.choice()).toBe('light');
    expect(appliedTheme()).toBe('light');
  });

  it("set('dark') updates the signal, data-theme and storage", () => {
    const theme = setup();

    theme.set('dark');

    expect(theme.choice()).toBe('dark');
    expect(appliedTheme()).toBe('dark');
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe('dark');
  });

  it('a storage failure does not interrupt set', () => {
    const theme = setup();
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('QuotaExceededError');
    });

    expect(() => theme.set('system')).not.toThrow();
    expect(theme.choice()).toBe('system');
    expect(appliedTheme()).toBe('system');
  });

  it('a storage failure on read falls back to light', () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('SecurityError');
    });
    const theme = setup();

    expect(theme.choice()).toBe('light');
  });
});
