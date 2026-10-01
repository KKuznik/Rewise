import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';

import { ArticleStatus, ArticleSummary } from '../articles/articles';
import { ArticleRow } from './article-row';

const TEST_ID = '22222222-2222-2222-2222-222222222222';

function articleSummary(status: ArticleStatus, overrides: Partial<ArticleSummary> = {}): ArticleSummary {
  return {
    id: 'a1',
    title: 'First',
    status,
    createdAt: '2026-09-30T10:00:00Z',
    questionCount: status === 'Ready' ? 5 : 0,
    excluded: false,
    openTestId: null,
    lastCompletedTest: null,
    ...overrides,
  };
}

describe('ArticleRow', () => {
  let fixture: ComponentFixture<ArticleRow>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ArticleRow],
      providers: [provideRouter([])],
    }).compileComponents();
    fixture = TestBed.createComponent(ArticleRow);
  });

  const el = () => fixture.nativeElement as HTMLElement;
  const text = (node: Element | null | undefined) => node?.textContent?.replace(/\s+/g, ' ').trim();
  const startButton = () => el().querySelector<HTMLButtonElement>('button.start-test');
  const toggle = () => el().querySelector<HTMLButtonElement>('button.toggle-exclusion');

  function render(
    article: ArticleSummary,
    inputs: { starting?: boolean; toggling?: boolean; error?: string | null } = {},
  ): void {
    fixture.componentRef.setInput('article', article);
    for (const [name, value] of Object.entries(inputs)) {
      fixture.componentRef.setInput(name, value);
    }
    fixture.detectChanges();
  }

  it.each<[ArticleStatus, string, string]>([
    ['Queued', 'Waiting in queue', 'badge-muted'],
    ['Generating', 'Generating questions', 'badge-muted'],
    ['Ready', 'Ready', 'badge-success'],
    ['Failed', 'Generation failed', 'badge-destructive'],
  ])('shows a %s article with its label and badge', (status, label, badge) => {
    render(articleSummary(status));

    const badgeEl = el().querySelector('.article-status');
    expect(badgeEl?.textContent).toBe(label);
    expect(badgeEl?.classList.contains('badge')).toBe(true);
    expect(badgeEl?.classList.contains(badge)).toBe(true);
  });

  it('links the title to the article', () => {
    render(articleSummary('Generating'));

    const link = el().querySelector('a');
    expect(link?.textContent).toBe('First');
    expect(link?.getAttribute('href')).toBe('/articles/a1');
  });

  it.each<ArticleStatus>(['Queued', 'Generating', 'Failed'])('shows no metadata or actions for a %s article', (status) => {
    render(articleSummary(status));

    expect(el().querySelector('button')).toBeNull();
    expect(el().querySelector('.test-link')).toBeNull();
    expect(el().querySelector('.question-count')).toBeNull();
    expect(el().querySelector('.article-actions')).toBeNull();
  });

  it('shows the metadata and actions for a Ready article', () => {
    render(articleSummary('Ready'));

    expect(text(el().querySelector('.article-meta .question-count'))).toBe('5 questions');
    expect(text(el().querySelector('.article-meta .last-test'))).toBe('Not tested yet');
    expect(text(el().querySelector('.article-actions button.start-test'))).toBe('Start test');
    expect(text(el().querySelector('.article-actions button.toggle-exclusion.btn-ghost'))).toBe(
      'Exclude from sessions',
    );
  });

  it('marks an excluded article with a warning badge', () => {
    render(articleSummary('Ready', { excluded: true }));

    const label = el().querySelector('.excluded');
    expect(text(label)).toBe('Excluded from sessions');
    expect(label?.classList.contains('badge')).toBe(true);
    expect(label?.classList.contains('badge-warning')).toBe(true);
    expect(text(toggle())).toBe('Include in sessions');
  });

  it('links "Continue test" as a button-styled link when a test is open', () => {
    render(articleSummary('Ready', { openTestId: TEST_ID }));

    const link = el().querySelector('a.test-link');
    expect(text(link)).toBe('Continue test');
    expect(link?.classList.contains('btn')).toBe(true);
    expect(link?.getAttribute('href')).toBe(`/tests/${TEST_ID}`);
    expect(startButton()).toBeNull();
  });

  it('emits startTest and disables the button with "Starting…" while starting', () => {
    render(articleSummary('Ready'));
    const startTest = vi.fn();
    fixture.componentInstance.startTest.subscribe(startTest);

    startButton()?.click();
    expect(startTest).toHaveBeenCalledTimes(1);

    render(articleSummary('Ready'), { starting: true });
    expect(startButton()?.disabled).toBe(true);
    expect(text(startButton())).toBe('Starting…');
    expect(toggle()?.disabled).toBe(false);
  });

  it('emits toggleExclusion and shows "Saving…" while saving', () => {
    render(articleSummary('Ready'));
    const toggleExclusion = vi.fn();
    fixture.componentInstance.toggleExclusion.subscribe(toggleExclusion);

    toggle()?.click();
    expect(toggleExclusion).toHaveBeenCalledTimes(1);

    render(articleSummary('Ready'), { toggling: true });
    expect(toggle()?.disabled).toBe(true);
    expect(text(toggle())).toBe('Saving…');
    expect(startButton()?.disabled).toBe(false);
  });

  it('shows the row error as an alert after the actions', () => {
    render(articleSummary('Ready'), { error: 'Could not update the article. Try again.' });

    const alert = el().querySelector('p.form-error[role="alert"]');
    expect(text(alert)).toBe('Could not update the article. Try again.');
    expect(el().querySelector('.article-actions + p.form-error')).toBe(alert);
  });
});
