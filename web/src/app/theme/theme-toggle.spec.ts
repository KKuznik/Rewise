import { TestBed } from '@angular/core/testing';

import { Theme } from './theme';
import { ThemeToggle } from './theme-toggle';

describe('ThemeToggle', () => {
  function clean(): void {
    localStorage.clear();
    delete document.documentElement.dataset['theme'];
  }

  beforeEach(async () => {
    clean();
    await TestBed.configureTestingModule({ imports: [ThemeToggle] }).compileComponents();
  });

  afterEach(() => {
    vi.restoreAllMocks();
    clean();
  });

  function render(): HTMLElement {
    const fixture = TestBed.createComponent(ThemeToggle);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  function select(element: HTMLElement): HTMLSelectElement {
    const found = element.querySelector('select');
    if (!found) {
      throw new Error('No <select> rendered.');
    }
    return found;
  }

  it('offers Light, Dark and System under an accessible "Theme" label', () => {
    const element = render();

    expect(element.querySelector('label')?.textContent).toContain('Theme');
    const labels = Array.from(select(element).options).map((option) => option.textContent?.trim());
    expect(labels).toEqual(['Light', 'Dark', 'System']);
  });

  it('shows the current choice', () => {
    TestBed.inject(Theme).set('system');
    const element = render();

    expect(select(element).value).toBe('system');
  });

  it('calls Theme.set with the chosen value', () => {
    const theme = TestBed.inject(Theme);
    const setSpy = vi.spyOn(theme, 'set');
    const element = render();

    const picker = select(element);
    picker.value = 'dark';
    picker.dispatchEvent(new Event('change'));

    expect(setSpy).toHaveBeenCalledWith('dark');
  });
});
