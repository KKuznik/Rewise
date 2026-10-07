import { ArticleSummary } from '../app/articles/articles';
import {
  apiKeyStatusEmpty,
  apiKeyStatusSet,
  articleApiKeyRequired,
  articleDetailsFailed,
  articleDetailsFailedApiKey,
  articleDetailsReady,
  articlesList,
  parseApiKeyRequired,
  parseApiKeyStatus,
  parseArticleSummaries,
  parseSessionShortage,
  sessionOpen,
  sessionShortage,
} from './contract';

describe('contract fixtures', () => {
  it('articles-list.json matches ArticleSummary[]', () => {
    expect(articlesList()).toHaveLength(9);
  });

  it('article-details-ready.json matches ArticleDetail', () => {
    expect(articleDetailsReady().status).toBe('Ready');
  });

  it('article-details-failed.json matches ArticleDetail', () => {
    expect(articleDetailsFailed().status).toBe('Failed');
  });

  it('session-shortage.json matches the 409 body of POST /api/sessions', () => {
    expect(sessionShortage()['missingQuestions']).toBe(5);
  });

  it('session-open.json matches OpenSession', () => {
    expect(sessionOpen().id).toBe('00000000-0000-0000-0000-0000000000e3');
  });

  it('api-key-status-set.json matches ApiKeyStatus', () => {
    expect(apiKeyStatusSet()).toEqual({
      configured: true,
      required: true,
      last4: 'abcd',
      updatedAt: '2026-10-03T08:00:00+00:00',
    });
  });

  it('api-key-status-empty.json matches ApiKeyStatus', () => {
    expect(apiKeyStatusEmpty()).toEqual({ configured: false, required: true, last4: null, updatedAt: null });
  });

  it('article-api-key-required.json matches the 409 body of POST /api/articles', () => {
    expect(articleApiKeyRequired()['code']).toBe('api-key-required');
  });

  it('article-details-failed-api-key.json matches ArticleDetail', () => {
    expect(articleDetailsFailedApiKey().error).toBe('ApiKeyRejected');
  });

  it('returns a fresh copy each time', () => {
    articlesList()[0].title = 'changed';

    expect(articlesList()[0].title).toBe('Excluded, post-add test completed');
  });
});

describe('contract guard', () => {
  const LABEL = 'articles-list.json';

  /** The list with row 3 replaced: the guard must name that row's field. */
  function listWithRow3(row: object): unknown[] {
    const rows: unknown[] = articlesList();
    rows[3] = row;
    return rows;
  }

  it('rejects an extra key', () => {
    const rows = listWithRow3({ ...articlesList()[3], isExcluded: true });

    expect(() => parseArticleSummaries(rows, LABEL)).toThrow('articles-list.json[3].isExcluded: unexpected key');
  });

  it('rejects a missing key', () => {
    const row: Partial<ArticleSummary> = { ...articlesList()[3] };
    delete row.excluded;

    expect(() => parseArticleSummaries(listWithRow3(row), LABEL)).toThrow('articles-list.json[3].excluded: missing');
  });

  it('rejects a value of the wrong type', () => {
    const rows = listWithRow3({ ...articlesList()[3], questionCount: '5' });

    expect(() => parseArticleSummaries(rows, LABEL)).toThrow('articles-list.json[3].questionCount');
  });

  it('rejects a status outside ArticleStatus', () => {
    const rows = listWithRow3({ ...articlesList()[3], status: 'Archived' });

    expect(() => parseArticleSummaries(rows, LABEL)).toThrow('articles-list.json[3].status');
  });

  it('names the nested field of a completed test', () => {
    const row = articlesList()[2];
    const rows = listWithRow3({ ...row, lastCompletedTest: { ...row.lastCompletedTest, isPostAdd: 'yes' } });

    expect(() => parseArticleSummaries(rows, LABEL)).toThrow('articles-list.json[3].lastCompletedTest.isPostAdd');
  });

  it('rejects a 409 body without one of its counters', () => {
    const body = sessionShortage();
    delete body['excludedArticles'];

    expect(() => parseSessionShortage(body, 'session-shortage.json')).toThrow(
      'session-shortage.json.excludedArticles: missing',
    );
  });

  it('rejects a key status without last4', () => {
    const body: Record<string, unknown> = { ...apiKeyStatusSet() };
    delete body['last4'];

    expect(() => parseApiKeyStatus(body, 'api-key-status-set.json')).toThrow('api-key-status-set.json.last4: missing');
  });

  it('rejects a 409 whose code is not api-key-required', () => {
    const body = { ...articleApiKeyRequired(), code: 'something-else' };

    expect(() => parseApiKeyRequired(body, 'article-api-key-required.json')).toThrow(
      'article-api-key-required.json.code',
    );
  });

  it('allows a traceId next to the 409 counters', () => {
    const body = { ...sessionShortage(), traceId: '00-abc-def-01' };

    expect(() => parseSessionShortage(body, 'session-shortage.json')).not.toThrow();
  });
});
