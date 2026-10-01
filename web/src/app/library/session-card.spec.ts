import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';

import { SessionCard } from './session-card';

const SESSION_ID = '22222222-2222-2222-2222-222222222222';

describe('SessionCard', () => {
  let fixture: ComponentFixture<SessionCard>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SessionCard],
      providers: [provideRouter([])],
    }).compileComponents();
    fixture = TestBed.createComponent(SessionCard);
  });

  const el = () => fixture.nativeElement as HTMLElement;
  const text = (node: Element | null | undefined) => node?.textContent?.replace(/\s+/g, ' ').trim();
  const button = () => el().querySelector<HTMLButtonElement>('button.start-session');

  function render(inputs: { openSessionId?: string | null; starting?: boolean; error?: string | null } = {}): void {
    for (const [name, value] of Object.entries(inputs)) {
      fixture.componentRef.setInput(name, value);
    }
    fixture.detectChanges();
  }

  it('describes the session under its heading', () => {
    render();

    expect(text(el().querySelector('h3'))).toBe('Cross-library session');
    expect(text(el().querySelector('.hint'))).toBe(
      'A mix of questions from your whole library, weighted toward the ones you get wrong.',
    );
  });

  it('offers a primary "Start session" button when no session is open', () => {
    render();

    expect(text(button())).toBe('Start session');
    expect(button()?.classList.contains('btn-primary')).toBe(true);
    expect(button()?.disabled).toBe(false);
    expect(el().querySelector('a.session-link')).toBeNull();
  });

  it('links "Continue session" to the open session as a primary action', () => {
    render({ openSessionId: SESSION_ID });

    const link = el().querySelector('a.session-link');
    expect(text(link)).toBe('Continue session');
    expect(link?.getAttribute('href')).toBe(`/tests/${SESSION_ID}`);
    expect(link?.classList.contains('btn-primary')).toBe(true);
    expect(button()).toBeNull();
  });

  it('disables the button and shows "Starting…" while starting', () => {
    render({ starting: true });

    expect(button()?.disabled).toBe(true);
    expect(text(button())).toBe('Starting…');
  });

  it('emits startSession on click', () => {
    render();
    const startSession = vi.fn();
    fixture.componentInstance.startSession.subscribe(startSession);

    button()?.click();

    expect(startSession).toHaveBeenCalledTimes(1);
  });

  it('shows the error message as an alert, and none without one', () => {
    render();
    expect(el().querySelector('[role="alert"]')).toBeNull();

    render({ error: 'Could not start the session. Try again.' });
    const alert = el().querySelector('p.form-error[role="alert"]');
    expect(text(alert)).toBe('Could not start the session. Try again.');
  });
});
