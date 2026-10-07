// Contract fixtures: literal API responses written by the backend's ContractFixtureTests
// (UPDATE_CONTRACT_FIXTURES=1). Specs read them only through the accessors below, which narrow the
// JSON to the frontend's types with the exact set of keys: a renamed, missing, retyped or extra field
// fails the spec with the field's path. Test-only: nothing in the app imports this file, and it must
// not import vitest, because the app build type-checks it too.

import {
  API_KEY_REQUIRED_CODE,
  ArticleDetail,
  ArticleStatus,
  ArticleSummary,
  CompletedTestSummary,
  GenerationError,
  PostAddTestSummary,
} from '../app/articles/articles';
import { ApiKeyStatus } from '../app/settings/api-key';
import { OpenSession, SessionShortage } from '../app/tests/tests';
import apiKeyStatusEmptyJson from './contract/api-key-status-empty.json';
import apiKeyStatusSetJson from './contract/api-key-status-set.json';
import articleApiKeyRequiredJson from './contract/article-api-key-required.json';
import articleDetailsFailedApiKeyJson from './contract/article-details-failed-api-key.json';
import articleDetailsFailedJson from './contract/article-details-failed.json';
import articleDetailsReadyJson from './contract/article-details-ready.json';
import articlesListJson from './contract/articles-list.json';
import sessionOpenJson from './contract/session-open.json';
import sessionShortageJson from './contract/session-shortage.json';

type Check = (value: unknown) => boolean;

/** One check per field of T: the compiler rejects a shape that misses a field or names one T does not have. */
type Shape<T> = { [K in keyof T]-?: Check };

/** A mismatch at a path relative to the value being checked; the caller prefixes its own part. */
class Mismatch extends Error {
  constructor(
    readonly path: string,
    readonly reason: string,
  ) {
    super(`${path}: ${reason}`);
  }
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

const isString: Check = (value) => typeof value === 'string';
const isNumber: Check = (value) => typeof value === 'number' && Number.isFinite(value);
const isBoolean: Check = (value) => typeof value === 'boolean';

function nullable(check: Check): Check {
  return (value) => value === null || check(value);
}

/** A Record over the union, so the compiler demands every member and nothing else. */
function oneOf<T extends string>(members: Record<T, true>): Check {
  return (value) => typeof value === 'string' && Object.hasOwn(members, value);
}

/** A nested object: its mismatch surfaces with the nested path. */
function shaped<T>(shape: Shape<T>): Check {
  return (value) => {
    checkShape(value, shape);
    return true;
  };
}

/** Exactly the keys of the shape (plus the allowed optional ones), each passing its check. */
function checkShape<T>(value: unknown, shape: Shape<T>, optional: Record<string, Check> = {}): asserts value is T {
  if (!isRecord(value)) {
    throw new Mismatch('', `expected an object, got ${JSON.stringify(value)}`);
  }
  const required: Record<string, Check> = shape;
  for (const key of Object.keys(required)) {
    if (!Object.hasOwn(value, key)) {
      throw new Mismatch(`.${key}`, 'missing');
    }
  }
  for (const [key, field] of Object.entries(value)) {
    const check = Object.hasOwn(required, key)
      ? required[key]
      : Object.hasOwn(optional, key)
        ? optional[key]
        : undefined;
    if (check === undefined) {
      throw new Mismatch(`.${key}`, 'unexpected key');
    }
    let passed: boolean;
    try {
      passed = check(field);
    } catch (error) {
      if (error instanceof Mismatch) {
        throw new Mismatch(`.${key}${error.path}`, error.reason);
      }
      throw error;
    }
    if (!passed) {
      throw new Mismatch(`.${key}`, `unexpected value ${JSON.stringify(field)}`);
    }
  }
}

/** Runs a check and turns a mismatch into an error that names the fixture and the field. */
function named(label: string, run: () => void): void {
  try {
    run();
  } catch (error) {
    if (error instanceof Mismatch) {
      throw new Error(`${label}${error.path}: ${error.reason}`, { cause: error });
    }
    throw error;
  }
}

const ARTICLE_STATUSES: Record<ArticleStatus, true> = { Queued: true, Generating: true, Ready: true, Failed: true };
const GENERATION_ERRORS: Record<GenerationError, true> = {
  Transient: true,
  InvalidOutput: true,
  Permanent: true,
  ApiKeyMissing: true,
  ApiKeyRejected: true,
};

const completedTestShape: Shape<CompletedTestSummary> = {
  id: isString,
  completedAt: isString,
  isPostAdd: isBoolean,
  correctCount: isNumber,
  incorrectCount: isNumber,
};

const articleSummaryShape: Shape<ArticleSummary> = {
  id: isString,
  title: isString,
  status: oneOf(ARTICLE_STATUSES),
  createdAt: isString,
  questionCount: isNumber,
  excluded: isBoolean,
  openTestId: nullable(isString),
  lastCompletedTest: nullable(shaped(completedTestShape)),
};

const postAddTestShape: Shape<PostAddTestSummary> = {
  id: isString,
  completedAt: nullable(isString),
  correctCount: isNumber,
  incorrectCount: isNumber,
};

const articleDetailShape: Shape<ArticleDetail> = {
  id: isString,
  title: isString,
  status: oneOf(ARTICLE_STATUSES),
  createdAt: isString,
  questionCount: isNumber,
  excluded: isBoolean,
  openTestId: nullable(isString),
  generationStartedAt: nullable(isString),
  error: nullable(oneOf(GENERATION_ERRORS)),
  postAddTest: nullable(shaped(postAddTestShape)),
  lastTest: nullable(shaped(completedTestShape)),
  completedTestCount: isNumber,
};

/** The ProblemDetails fields the 409 of POST /api/sessions carries next to the counters. */
interface ProblemDetails {
  type: string;
  title: string;
  status: number;
  detail: string;
}

const sessionShortageShape: Shape<SessionShortage & ProblemDetails> = {
  requiredQuestions: isNumber,
  availableQuestions: isNumber,
  missingQuestions: isNumber,
  articlesAwaitingFirstTest: isNumber,
  excludedArticles: isNumber,
  type: isString,
  title: isString,
  status: isNumber,
  detail: isString,
};

/** traceId is random per request, when the problem details service adds it at all. */
const PROBLEM_OPTIONAL: Record<string, Check> = { traceId: isString };

const openSessionShape: Shape<OpenSession> = {
  id: isString,
};

const apiKeyStatusShape: Shape<ApiKeyStatus> = {
  configured: isBoolean,
  required: isBoolean,
  last4: nullable(isString),
  updatedAt: nullable(isString),
};

/** The 409 of POST /api/articles and /retry without a key: recognised by its `code`, so the value is checked too. */
const apiKeyRequiredShape: Shape<ProblemDetails & { code: string }> = {
  type: isString,
  title: isString,
  status: isNumber,
  detail: isString,
  code: (value) => value === API_KEY_REQUIRED_CODE,
};

export function parseArticleSummaries(value: unknown, label: string): ArticleSummary[] {
  if (!Array.isArray(value)) {
    throw new Error(`${label}: expected an array`);
  }
  const rows: unknown[] = value;
  return rows.map((row, index) => {
    named(`${label}[${index}]`, () => checkShape(row, articleSummaryShape));
    return row as ArticleSummary;
  });
}

export function parseArticleDetail(value: unknown, label: string): ArticleDetail {
  named(label, () => checkShape(value, articleDetailShape));
  return value as ArticleDetail;
}

/** Checks the 409 body and returns it whole: the ProblemDetails fields stay for a spec to flush. */
export function parseSessionShortage(value: unknown, label: string): Record<string, unknown> {
  named(label, () => checkShape(value, sessionShortageShape, PROBLEM_OPTIONAL));
  return value as Record<string, unknown>;
}

export function parseApiKeyStatus(value: unknown, label: string): ApiKeyStatus {
  named(label, () => checkShape(value, apiKeyStatusShape));
  return value as ApiKeyStatus;
}

/** Checks the 409 body and returns it whole, for a spec to flush. */
export function parseApiKeyRequired(value: unknown, label: string): Record<string, unknown> {
  named(label, () => checkShape(value, apiKeyRequiredShape, PROBLEM_OPTIONAL));
  return value as Record<string, unknown>;
}

export function parseOpenSession(value: unknown, label: string): OpenSession {
  named(label, () => checkShape(value, openSessionShape));
  return value as OpenSession;
}

// Each accessor returns a fresh copy: the JSON modules are shared by every spec of a run.

/** GET /api/articles: one row per state the API can return, newest first. */
export function articlesList(): ArticleSummary[] {
  return parseArticleSummaries(structuredClone(articlesListJson), 'articles-list.json');
}

/** GET /api/articles/{id} of a Ready, excluded article with a post-add test, a later test and an open one. */
export function articleDetailsReady(): ArticleDetail {
  return parseArticleDetail(structuredClone(articleDetailsReadyJson), 'article-details-ready.json');
}

/** GET /api/articles/{id} of an article whose generation failed. */
export function articleDetailsFailed(): ArticleDetail {
  return parseArticleDetail(structuredClone(articleDetailsFailedJson), 'article-details-failed.json');
}

/** The raw 409 body of POST /api/sessions below the threshold, checked, for HttpTestingController.flush. */
export function sessionShortage(): Record<string, unknown> {
  return parseSessionShortage(structuredClone(sessionShortageJson), 'session-shortage.json');
}

/** GET /api/sessions/open while a session is open. */
export function sessionOpen(): OpenSession {
  return parseOpenSession(structuredClone(sessionOpenJson), 'session-open.json');
}

/** GET /api/settings/api-key with a saved key. */
export function apiKeyStatusSet(): ApiKeyStatus {
  return parseApiKeyStatus(structuredClone(apiKeyStatusSetJson), 'api-key-status-set.json');
}

/** GET /api/settings/api-key without a key, while the generator needs one. */
export function apiKeyStatusEmpty(): ApiKeyStatus {
  return parseApiKeyStatus(structuredClone(apiKeyStatusEmptyJson), 'api-key-status-empty.json');
}

/** The raw 409 body of POST /api/articles (and /retry) without an API key, checked, for HttpTestingController.flush. */
export function articleApiKeyRequired(): Record<string, unknown> {
  return parseApiKeyRequired(structuredClone(articleApiKeyRequiredJson), 'article-api-key-required.json');
}

/** GET /api/articles/{id} of an article whose generation failed because OpenAI rejected the account's key. */
export function articleDetailsFailedApiKey(): ArticleDetail {
  return parseArticleDetail(structuredClone(articleDetailsFailedApiKeyJson), 'article-details-failed-api-key.json');
}
