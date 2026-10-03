import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';

import { AUTH_STORAGE_KEY } from '../auth/auth';
import { articlesList, sessionOpen, sessionShortage } from '../../testing/contract';
import { Library } from './library';

// The library rendered from the API's own responses (web/src/testing/contract/): every row state the
// API returns, and where each action's error lands. The expected labels, actions and texts are written
// out from the product rules, not read from the fixtures: the fixture is the input, not the oracle.

/** The fixture's article ids: a1 is the oldest row, a9 the newest. */
const id = (short: string) => `00000000-0000-0000-0000-0000000000${short}`;

const TEST_ID = '22222222-2222-2222-2222-222222222222';

interface RowExpectation {
  status: string;
  badgeClass: string;
  excluded: boolean;
  /** Null: the row shows no Ready details and no actions. */
  ready: {
    questions: string;
    lastTest: string;
    /** The open test to continue; null offers "Start test". */
    continueTest: string | null;
    toggle: string;
  } | null;
}

// Dates are the fixture's 08:10 UTC, rendered in UTC: src/testing/timezone.setup.ts pins the zone for every spec.
const ROWS: [string, RowExpectation][] = [
  [
    'a9',
    {
      status: 'Ready',
      badgeClass: 'badge-success',
      excluded: true,
      ready: {
        questions: '5 questions',
        lastTest: 'Last test: 5 correct, 0 incorrect · Oct 9, 2026 (post-add)',
        continueTest: null,
        toggle: 'Include in sessions',
      },
    },
  ],
  [
    'a8',
    {
      status: 'Ready',
      badgeClass: 'badge-success',
      excluded: true,
      ready: {
        questions: '5 questions',
        lastTest: 'Last test: 4 correct, 1 incorrect · Oct 10, 2026',
        continueTest: id('d8'),
        toggle: 'Include in sessions',
      },
    },
  ],
  [
    'a7',
    {
      status: 'Ready',
      badgeClass: 'badge-success',
      excluded: false,
      ready: {
        questions: '5 questions',
        lastTest: 'Last test: 3 correct, 2 incorrect · Oct 7, 2026 (post-add)',
        continueTest: null,
        toggle: 'Exclude from sessions',
      },
    },
  ],
  [
    'a6',
    {
      status: 'Ready',
      badgeClass: 'badge-success',
      excluded: false,
      ready: {
        questions: '5 questions',
        lastTest: 'Not tested yet',
        continueTest: id('b6'),
        toggle: 'Exclude from sessions',
      },
    },
  ],
  [
    'a5',
    {
      status: 'Ready',
      badgeClass: 'badge-success',
      excluded: false,
      ready: {
        questions: '1 question',
        lastTest: 'Not tested yet',
        continueTest: null,
        toggle: 'Exclude from sessions',
      },
    },
  ],
  [
    'a4',
    {
      status: 'Ready',
      badgeClass: 'badge-success',
      excluded: false,
      ready: {
        questions: '5 questions',
        lastTest: 'Not tested yet',
        continueTest: null,
        toggle: 'Exclude from sessions',
      },
    },
  ],
  [
    'a3',
    { status: 'Generation failed', badgeClass: 'badge-destructive', excluded: false, ready: null },
  ],
  [
    'a2',
    { status: 'Generating questions', badgeClass: 'badge-muted', excluded: false, ready: null },
  ],
  ['a1', { status: 'Waiting in queue', badgeClass: 'badge-muted', excluded: false, ready: null }],
];

describe('Library on the contract fixtures', () => {
  let fixture: ComponentFixture<Library>;
  let httpTesting: HttpTestingController;
  let navigate: ReturnType<typeof vi.spyOn>;

  beforeEach(async () => {
    localStorage.clear();
    localStorage.setItem(
      AUTH_STORAGE_KEY,
      JSON.stringify({ accessToken: 'a', refreshToken: 'r', expiresAt: 1 }),
    );
    await TestBed.configureTestingModule({
      imports: [Library],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    httpTesting = TestBed.inject(HttpTestingController);
    navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    fixture = TestBed.createComponent(Library);
    fixture.detectChanges();
  });

  afterEach(() => {
    vi.restoreAllMocks();
    localStorage.clear();
    // A throwing verify() would also skip TestBed's own reset and fail every later spec in this file.
    try {
      httpTesting.verify();
    } finally {
      TestBed.resetTestingModule();
    }
  });

  const el = () => fixture.nativeElement as HTMLElement;
  const text = (node: Element | null | undefined) => node?.textContent?.replace(/\s+/g, ' ').trim();

  /** The list item of the fixture's article, found by its link; read again after every change. */
  function row(short: string): Element {
    const link = el().querySelector(`.articles li a[href="/articles/${id(short)}"]`);
    const item = link?.closest('li');
    if (item === null || item === undefined) {
      throw new Error(`no row for ${short}`);
    }
    return item;
  }

  const startButton = (short: string) =>
    row(short).querySelector<HTMLButtonElement>('button.start-test');
  const toggle = (short: string) =>
    row(short).querySelector<HTMLButtonElement>('button.toggle-exclusion');
  const rowError = (short: string) => row(short).querySelector('[role="alert"]');
  const sessionButton = () => el().querySelector<HTMLButtonElement>('button.start-session');

  /** Loads the page on the fixture list; the open session comes from its fixture or is absent (204). */
  async function load(openSession: 'open' | 'none' = 'none'): Promise<void> {
    httpTesting.expectOne('/api/me').flush({ email: 'me@example.test' });
    httpTesting.expectOne('/api/articles').flush(articlesList());
    const open = httpTesting.expectOne('/api/sessions/open');
    if (openSession === 'open') {
      open.flush(sessionOpen());
    } else {
      open.flush(null, { status: 204, statusText: 'No Content' });
    }
    await fixture.whenStable();
  }

  /** "network" is a failure without an answer: HttpClient reports it as status 0. */
  type Failure = 'server' | 'network' | 'bad-request';

  function fail(url: string, failure: Failure): void {
    const request = httpTesting.expectOne(url);
    if (failure === 'network') {
      request.error(new ProgressEvent('error'));
    } else if (failure === 'bad-request') {
      request.flush(null, { status: 400, statusText: 'Bad Request' });
    } else {
      request.flush(null, { status: 500, statusText: 'Server Error' });
    }
  }

  it('renders the rows in the order of the list', async () => {
    await load();

    const hrefs = Array.from(el().querySelectorAll('.articles li a.article-title')).map((link) =>
      link.getAttribute('href'),
    );
    expect(hrefs).toEqual(
      ['a9', 'a8', 'a7', 'a6', 'a5', 'a4', 'a3', 'a2', 'a1'].map(
        (short) => `/articles/${id(short)}`,
      ),
    );
  });

  it.each(ROWS)('renders row %s with its status, labels and actions', async (short, expected) => {
    await load();
    const item = row(short);

    const badge = item.querySelector('.article-status');
    expect(text(badge)).toBe(expected.status);
    for (const badgeClass of ['badge-success', 'badge-destructive', 'badge-muted']) {
      expect(badge?.classList.contains(badgeClass)).toBe(badgeClass === expected.badgeClass);
    }
    if (expected.excluded) {
      expect(text(item.querySelector('.excluded'))).toBe('Excluded from sessions');
    } else {
      expect(item.querySelector('.excluded')).toBeNull();
    }

    const ready = expected.ready;
    if (ready === null) {
      expect(item.querySelector('.question-count')).toBeNull();
      expect(item.querySelector('.last-test')).toBeNull();
      expect(item.querySelector('.article-actions')).toBeNull();
      expect(item.querySelector('a.test-link')).toBeNull();
      expect(item.querySelector('button')).toBeNull();
      return;
    }
    expect(text(item.querySelector('.question-count'))).toBe(ready.questions);
    expect(text(item.querySelector('.last-test'))).toBe(ready.lastTest);
    const link = item.querySelector('a.test-link');
    if (ready.continueTest === null) {
      expect(link).toBeNull();
      expect(text(item.querySelector('button.start-test'))).toBe('Start test');
    } else {
      expect(text(link)).toBe('Continue test');
      expect(link?.getAttribute('href')).toBe(`/tests/${ready.continueTest}`);
      expect(item.querySelector('button.start-test')).toBeNull();
    }
    expect(text(item.querySelector('button.toggle-exclusion'))).toBe(ready.toggle);
    expect(item.querySelector('[role="alert"]')).toBeNull();
  });

  it.each<Failure>(['server', 'network'])(
    'shows a failed start (%s) only under the clicked row and gives the button back',
    async (failure) => {
      await load();

      startButton('a4')?.click();
      fail(`/api/articles/${id('a4')}/tests`, failure);
      await fixture.whenStable();

      expect(text(rowError('a4'))).toBe('Could not start the test. Try again.');
      expect(el().querySelectorAll('.articles [role="alert"]')).toHaveLength(1);
      expect(startButton('a4')?.disabled).toBe(false);
      expect(text(startButton('a4'))).toBe('Start test');
      expect(navigate).not.toHaveBeenCalled();
      httpTesting.expectNone('/api/articles');
    },
  );

  it('shows a 409 start with its own message under the clicked row', async () => {
    await load();

    startButton('a7')?.click();
    httpTesting
      .expectOne(`/api/articles/${id('a7')}/tests`)
      .flush(null, { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();

    expect(text(rowError('a7'))).toBe(
      'The test could not start right now. Reload the page and try again.',
    );
    expect(el().querySelectorAll('.articles [role="alert"]')).toHaveLength(1);
    expect(startButton('a7')?.disabled).toBe(false);
  });

  it("clears a row's start error when its toggle is clicked, keeping another row's error", async () => {
    await load();
    startButton('a5')?.click();
    fail(`/api/articles/${id('a5')}/tests`, 'server');
    startButton('a4')?.click();
    fail(`/api/articles/${id('a4')}/tests`, 'server');
    await fixture.whenStable();
    expect(text(rowError('a4'))).toBe('Could not start the test. Try again.');

    toggle('a4')?.click();
    fixture.detectChanges();

    expect(rowError('a4')).toBeNull();
    expect(text(rowError('a5'))).toBe('Could not start the test. Try again.');
    httpTesting
      .expectOne(`/api/articles/${id('a4')}/exclusion`)
      .flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();
    expect(rowError('a4')).toBeNull();
    expect(text(rowError('a5'))).toBe('Could not start the test. Try again.');
  });

  it("clears a row's exclusion error when its start is clicked, keeping another row's error", async () => {
    await load();
    toggle('a4')?.click();
    fail(`/api/articles/${id('a4')}/exclusion`, 'server');
    toggle('a7')?.click();
    fail(`/api/articles/${id('a7')}/exclusion`, 'server');
    await fixture.whenStable();
    expect(text(rowError('a7'))).toBe('Could not update the article. Try again.');

    startButton('a7')?.click();
    fixture.detectChanges();

    expect(rowError('a7')).toBeNull();
    expect(text(rowError('a4'))).toBe('Could not update the article. Try again.');
    httpTesting
      .expectOne(`/api/articles/${id('a7')}/tests`)
      .flush({ id: TEST_ID }, { status: 201, statusText: 'Created' });
    await fixture.whenStable();
    expect(navigate).toHaveBeenCalledWith(`/tests/${TEST_ID}`);
  });

  it("keeps a row's error after another row's 404 reloads the list", async () => {
    await load();
    startButton('a4')?.click();
    fail(`/api/articles/${id('a4')}/tests`, 'server');
    await fixture.whenStable();

    startButton('a7')?.click();
    httpTesting
      .expectOne(`/api/articles/${id('a7')}/tests`)
      .flush(null, { status: 404, statusText: 'Not Found' });
    httpTesting.expectOne('/api/articles').flush(articlesList());
    await fixture.whenStable();

    // Author's decision: the error map outlives a reload; only the row's own next action clears it.
    expect(text(rowError('a4'))).toBe('Could not start the test. Try again.');
    expect(rowError('a7')).toBeNull();
    expect(el().querySelectorAll('.articles li')).toHaveLength(9);
  });

  it('disables both actions of a row while both are in flight, leaving the other rows active', async () => {
    await load();

    startButton('a4')?.click();
    toggle('a4')?.click();
    fixture.detectChanges();

    expect(startButton('a4')?.disabled).toBe(true);
    expect(text(startButton('a4'))).toBe('Starting…');
    expect(toggle('a4')?.disabled).toBe(true);
    expect(text(toggle('a4'))).toBe('Saving…');
    for (const short of ['a9', 'a7', 'a5']) {
      expect(startButton(short)?.disabled).toBe(false);
    }
    for (const short of ['a9', 'a8', 'a7', 'a6', 'a5']) {
      expect(toggle(short)?.disabled).toBe(false);
    }

    httpTesting
      .expectOne(`/api/articles/${id('a4')}/exclusion`)
      .flush(null, { status: 204, statusText: 'No Content' });
    httpTesting
      .expectOne(`/api/articles/${id('a4')}/tests`)
      .flush({ id: TEST_ID }, { status: 201, statusText: 'Created' });
    await fixture.whenStable();
  });

  it.each<Failure>(['bad-request', 'network'])(
    'shows a failed exclusion change (%s) only under its own row and gives the toggle back',
    async (failure) => {
      await load();

      toggle('a9')?.click();
      fail(`/api/articles/${id('a9')}/exclusion`, failure);
      await fixture.whenStable();

      expect(text(rowError('a9'))).toBe('Could not update the article. Try again.');
      expect(el().querySelectorAll('.articles [role="alert"]')).toHaveLength(1);
      expect(toggle('a9')?.disabled).toBe(false);
      expect(text(toggle('a9'))).toBe('Include in sessions');
      expect(text(row('a9').querySelector('.excluded'))).toBe('Excluded from sessions');
      httpTesting.expectNone('/api/articles');
    },
  );

  it('links "Continue session" to the open session of session-open.json', async () => {
    await load('open');

    const link = el().querySelector('a.session-link');
    expect(text(link)).toBe('Continue session');
    expect(link?.getAttribute('href')).toBe(`/tests/${id('e3')}`);
    expect(sessionButton()).toBeNull();
    httpTesting.expectNone('/api/sessions');
  });

  it('shows what is missing from session-shortage.json and gives the button back', async () => {
    await load();

    sessionButton()?.click();
    httpTesting
      .expectOne('/api/sessions')
      .flush(sessionShortage(), { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();

    expect(text(el().querySelector('.session [role="alert"]'))).toBe(
      'A session needs 10 questions; you have 5 (5 missing). ' +
        'Finish the first test of 3 articles to add their questions. ' +
        '2 articles excluded from sessions — include them to use their questions.',
    );
    expect(sessionButton()?.disabled).toBe(false);
    expect(text(sessionButton())).toBe('Start session');
    expect(navigate).not.toHaveBeenCalled();
  });

  it('shows a generic message when the session start fails on the network', async () => {
    await load();

    sessionButton()?.click();
    fail('/api/sessions', 'network');
    await fixture.whenStable();

    expect(text(el().querySelector('.session [role="alert"]'))).toBe(
      'Could not start the session. Try again.',
    );
    expect(sessionButton()?.disabled).toBe(false);
    expect(navigate).not.toHaveBeenCalled();
  });
});
