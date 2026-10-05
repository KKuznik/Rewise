---
date: 2026-10-05T11:04:10+02:00
researcher: Claude (Opus 5.5) for konrad.kuznicki
git_commit: 4bc7e8f
branch: main
repository: rewise (local, no remote)
topic: "Ground rollout Phase 3 of test-plan.md — risks #5 (IDOR across accounts) and #7 (daily generation limit bypass)"
tags: [research, testing, FR-003, IDOR, rate-limit, Api, Data, Generation]
status: complete
last_updated: 2026-10-05
last_updated_by: Claude (Opus 5.5)
---

# Research: Bariera kont i nadużycia (test-plan Phase 3, risks #5 and #7)

**Date**: 2026-10-05T11:04:10+02:00
**Researcher**: Claude (Opus 5.5) for konrad.kuznicki
**Git Commit**: 4bc7e8f (working tree has uncommitted `context/foundation/test-plan.md`, `.claude/prompts/m3l2-ad-hoc-testing.md` and this change folder)
**Branch**: main
**Repository**: rewise (local only)

## Research Question

Ground rollout Phase 3 of `context/foundation/test-plan.md`. Risk #5: prove that every `/api` endpoint called with another account's id returns 404 and changes no row (writes as well as reads), and that a new endpoint without a two-account test gets detected; challenge "the global query filter protects everything, writes included". Risk #7: prove that a request over the 24 h limit gets 429 and saves nothing, also via retry and under parallel requests; challenge "the limit counts additions, so it counts retries too"; avoid a sequential-only test.

## Summary

**Risk #5: the production barrier holds on every inspected path. The gaps are in coverage and in detecting new endpoints.**

- There are 13 `/api` routes, plus `/health` outside the group (`Program.cs:189,193`). 6 of them take a resource id in the path, and 1 takes a resource id in the body (`questionId`, `Api/TestSessionEndpoints.cs:269`). Every one of those 7 ids is resolved through a filtered DbSet before anything is written (details below).
- The write side is not covered by the query filter alone. It has two more layers:
  - `EnforceAccountBarrier` in `SaveChanges` (`Data/RewiseDbContext.cs:200-233`, line numbers of that file alone).
  - `AccountId` as a concurrency token (`:181`).
  - The handlers themselves also load the tracked entity through the filter first (`Api/ArticleEndpoints.cs:263,328`, `Api/TestSessionEndpoints.cs:65,274`).
- The only `IgnoreQueryFilters` in app code is the worker pick-up (`Generation/GenerationProcessor.cs:33-34`, marked). `BarrierGuardTests` guards against unmarked copies of it.
- Existing HTTP two-account tests cover 6 of the 7 id-bearing inputs, with a DB-unchanged assertion on every write among them (table below). Gaps:
  - **(G1)** Own test + another account's `questionId` is not tested over HTTP.
  - **(G2)** No test enumerates registered endpoints, so a new route without a two-account test is not detected.
  - **(G3)** The cross-library session is only partly covered from the "attacker with no data" side.
  - **(G4)** `GET /api/articles/{id}` asserts the status only.
- **Correction to the guidance:** "every endpoint with a foreign id → 404" is too broad.
  - A foreign `questionId` in the body of `POST /api/tests/{own}/answers` yields **400** "The question is not part of this test." (`Api/TestSessionEndpoints.cs:294-299`). That is the same response as a non-existent question, so it does not reveal that the question exists.
  - 4 endpoints take no id at all (`POST|GET /api/articles` without an id, `POST /api/sessions`, `GET /api/sessions/open`, `GET /api/me`). For them the property is "another account's rows neither appear nor count", not a 404.
  - The 4 auth routes have no resource id at all.

**Risk #7: the sequential limit holds and counts retries. The parallel bypass is real and has no guard in the code.**

- The count is `GenerationRequests.CountAsync(r => r.RequestedAt > now − 24h)` (`Api/ArticleEndpoints.cs:378-382`). It counts both `Add` and `Retry` rows (`:117-122`, `:289-294`), so "retries are counted" holds for **manual** retries.
- Automatic worker retries write no `GenerationRequest`. They are capped at `MaxAttempts` (2) per counted request (`Generation/GenerationProcessor.cs:73,162`, `GenerationOptions.cs:40-42`).
- On both paths a 429 returns before any `SaveChanges` (`ArticleEndpoints.cs:101-105`, `:278-281`), so a sequential 429 saves nothing. The existing tests prove this (`ArticleEndpointsTests.cs:136-157`, `:506-518`).
- **The race:** the check is COUNT then INSERT in two separate statements at Postgres's default Read Committed.
  - The inspected `.cs` files outside `bin/` and `obj/` contain no transaction, lock, `FOR UPDATE`, advisory lock or unique constraint (grep: `BeginTransaction|IsolationLevel|pg_advisory|FOR UPDATE|EnableRetryOnFailure` → 0 hits).
  - N requests that all count before any of them commits are all accepted. At c = L − 1 that is up to L + N − 1 in the window.
  - Mixed traffic races the same way: add + add, add + retry, and retries of *different* articles.
  - Two retries of the *same* article cannot both win: one loses on `xmin` and gets 409 (`ArticleEndpoints.cs:300-305`).
- No test in `tests/rewise.Tests` issues concurrent requests: there is no `WhenAll`, `Parallel` or `Task.Run` in `ArticleEndpointsTests.cs` or `GenerationProcessorTests.cs`.
- **Consequence for the phase:** a correct parallel test **fails on the current code**. Phase 3 is therefore not test-only. It needs a fix in `CreateAsync`/`RetryAsync`, or the author's explicit acceptance of the overshoot (see Open Questions).

## Detailed Findings

### Endpoint inventory (risk #5)

The `/api` group is `app.MapGroup("/api").RequireAuthorization().AddEndpointFilter<CurrentAccountFilter>()` (`Program.cs:193`). The filter sets `CurrentAccount.Id` from the `NameIdentifier` claim, or returns 401 (`Api/CurrentAccountFilter.cs:21-26`). It skips endpoints that carry `IAllowAnonymous` (`:16`).

| Route | Foreign-id input | Resolution before any write | Existing two-account test | DB re-read after |
|---|---|---|---|---|
| `POST /api/articles` | none | no read; `SaveChanges` stamps `AccountId` on Added (`RewiseDbContext.cs:215-218`) | `Another_accounts_requests_do_not_count_towards_the_limit` `ArticleEndpointsTests.cs:172` | no (status only) |
| `GET /api/articles` | none | filtered `Articles`, subqueries over filtered `Questions`/`TestSessions`/`Answers` (`ArticleEndpoints.cs:135-165`) | `ArticleIsolationTests.cs:37`, `:77`; `ArticleEndpointsTests.cs:185` | n/a (read); body asserted |
| `GET /api/articles/{id}` | path `id` | filtered `Articles` → 404 (`:184-203`) | `ArticleEndpointsTests.cs:204`; `ArticleIsolationTests.cs:52,67` | n/a; **status only (G4)** |
| `POST /api/articles/{id}/retry` | path `id` | tracked load through the filter, 404 before the limit check (`:263-267`) | `Retry_of_another_accounts_article_returns_404_and_changes_nothing` `ArticleEndpointsTests.cs:490` | yes |
| `PUT /api/articles/{id}/exclusion` | path `id` | tracked load through the filter (`:328-332`) | `ArticleIsolationTests.cs:77` (true and false) | yes |
| `POST /api/articles/{id}/tests` | path `id` | filtered `Articles` → 404 (`TestSessionEndpoints.cs:65-73`) | `TestSessionEndpointsTests.cs:169` (call `:177`) | yes (`:189-193`) |
| `GET /api/tests/{id}` | path `id` | `LoadStateAsync` over filtered `TestSessions` (`:389-397`) | `TestSessionEndpointsTests.cs:179,185`; `CrossLibrarySessionEndpointsTests.cs:447` (`:459,466`) | n/a |
| `POST /api/tests/{id}/answers` | path `id` | tracked filtered `TestSessions` → 404 (`:274-278`) | `TestSessionEndpointsTests.cs:181,187`; `CrossLibrarySessionEndpointsTests.cs:460,467` | yes (`:191`; CrossLibrary `:471`) |
| same, body `questionId` | body `questionId` | join of filtered `TestSessionQuestions` (this test only) with filtered `Questions` → 400 (`:288-299`) | **none over HTTP (G1)**; same-account `outsideTest` case `TestSessionEndpointsTests.cs:257,270`; DbContext-level FK test `TestSessionIsolationTests.cs:194` | — |
| `POST /api/sessions` | none | `FindOpenSessionAsync` and `SessionPool.LoadAsync` over filtered sets (`:155,164`) | `CrossLibrarySessionEndpointsTests.cs:447` (`:458`, 409 with `Available == 5`) | yes (`:473`) |
| `GET /api/sessions/open` | none | filtered `TestSessions` (`:373-378`) | same test (`:461,468`, 204) | n/a |
| `GET /api/me` | none | `db.Users` by the caller's own id, not IAccountOwned (`MeEndpoints.cs:21-30`) | `Me_returns_each_callers_own_email` `IsolationTests.cs:193` | n/a |
| `POST /api/auth/register\|login\|refresh` | none (anonymous, `AuthEndpoints.cs:30-32`) | Identity | none (single-account `AuthTests`) | — |
| `POST /api/auth/logout` | none; acts on the token's own user (`:81-89`) | Identity security stamp | none | — |

On `refresh`: the refresh token itself carries the identity, so no account-B id can be supplied. A stolen token is a different risk, not IDOR, and is outside #5.

### Why writes hold even without the read check (challenge to "the filter protects writes")

The filter (`RewiseDbContext.cs:176`) alone does **not** protect writes. `Attach`/`Update`/`Remove` of an entity built from a raw id bypass it. The guard against that is `EnforceAccountBarrier` (`:200-233`):

- An Added row gets the current account (`:215-218`).
- A Modified or Deleted row whose original `AccountId` is not the caller's throws (`:221-226`).
- Changing `AccountId` throws (`:227-231`).
- `AccountId` is also a concurrency token (`:181`), so a forged original value matches 0 rows and throws `DbUpdateConcurrencyException`.

These layers are tested at DbContext level in `IsolationTests.cs` (test-only `Probe` entity), `ArticleIsolationTests.cs:14-206` and `TestSessionIsolationTests.cs:12-79`.

**The FK hole that the handlers avoid.**

- `GenerationRequest.ArticleId`, `TestSession.ArticleId` and `TestSessionQuestion.QuestionId` are plain FKs (`RewiseDbContext.cs:85,95,122`). The database checks only that the referenced row exists, not who owns it.
- So a new row created from a *raw* foreign id would pass both the FK and `EnforceAccountBarrier`: the new row is the caller's own, while the referenced row belongs to someone else.
- Today no handler does this. Each one reads the referenced row through the filter first (the comment at `ArticleEndpoints.cs:261-262` says so explicitly).
- This is the failure path a new endpoint is most likely to reintroduce, and only an HTTP two-account test with a DB re-read catches it.
- The `Answer` → `TestSessionQuestion` composite FK (`RewiseDbContext.cs:133-137`) closes the same hole for answers at the schema level. It is scoped to the test, not to the account. The account side holds because the test itself was loaded through the filter.

**Barrier exceptions in app code.**

- Inspected: all `*.cs` outside `bin/`, `obj/` and `Migrations/`. There is exactly 1 `IgnoreQueryFilters`, at `GenerationProcessor.cs:33-34`. It reads only `(Id, AccountId)`, and every later step runs under the owner's account (`:51-55`).
- The raw-SQL hits are in tests only (`ArticleIsolationTests.cs:217,220`, `MigrationTests.cs:42,65`). `BarrierGuardTests` skips test files (`BarrierGuardTests.cs:52-58`).
- `BarrierGuardTests` is a source regex scan for `IgnoreQueryFilters(`, `ExecuteSql*|FromSql*|SqlQuery*` and `SetProperty(…AccountId` without a `// barrier-exception:` marker (`:11-17`). It does **not** look at routes or test coverage.

### Detecting a new endpoint (G2)

- No test reads `EndpointDataSource`/`RouteEndpoint`; a grep over `tests/rewise.Tests` found 0 hits.
- The existing 401 checks are hand-written lists:
  - `ArticleEndpointsTests.cs:689-695` covers the 5 article routes.
  - `AuthTests.cs:127` and `IsolationTests.cs:203` cover single routes.
- The cheapest detector is an integration test that:
  1. Resolves `EndpointDataSource` from the `ApiFactory` host.
  2. Takes every `RouteEndpoint` whose pattern starts with `/api` (method + pattern).
  3. Compares that set with a committed registry of routes that have a two-account test, each with a declared expectation (404 + no change / foreign rows invisible / anonymous / no resource).
- A new route then fails the test until someone classifies it. That makes the "przegląd po pełnej liście endpointów" (review against the full endpoint list) mechanical instead of a one-time review.
- To make a registry entry *prove* something, the same test class can drive a generic cross-account probe for each id-bearing route: create A's resource, call as B, expect 404, then compare A's row snapshot before and after.

### Daily limit (risk #7)

- **Option:** `DailyGenerationLimit = 20`, `[Range(1, int.MaxValue)]`, documented as "adds and retries per account in any 24 hours" (`Articles/ArticleOptions.cs:22-24`; `appsettings.json:13`).
- **Window:**
  - rolling and exclusive, `RequestedAt > now − 24h` (`ArticleEndpoints.cs:380-381`);
  - the clock is `TimeProvider` (`Program.cs:62-63`, `TimeProvider.System`);
  - the account scope comes from the query filter;
  - the index is non-unique `(account_id, requested_at)` (`RewiseDbContext.cs:87`, `Migrations/20260929134551_AddArticles.cs:113-116`).
- **Add path:**
  1. validate (400, `:83-98`);
  2. count (`:101`) → 429 (`:104`);
  3. add `Article` + `GenerationRequest(Add)` (`:116-122`);
  4. one `SaveChanges` (`:125`).
- **Retry path:**
  1. load through the filter (`:263`) → 404;
  2. non-`Failed` → 409 (`:269-274`);
  3. count → 429 (`:278-281`);
  4. reset to `Queued`, `GenerationAttempts = 0` (`:284-288`);
  5. add `GenerationRequest(Retry)` (`:289-294`);
  6. `SaveChanges` with an `xmin` conflict → 409 (`:296-306`).
  - Each counted retry can buy up to `MaxAttempts` model calls.
- **Worker:**
  - `GenerationAttempts++` is saved before the model call (`GenerationProcessor.cs:73-75`);
  - it re-queues only while `attempts < MaxAttempts` and the category is not `Permanent` (`:162`);
  - a stale `Generating` article with no attempts left fails without a call (`:65-69`);
  - the OpenAI client has `maxRetries: 0` (`OpenAiQuestionGenerator.cs:11,60`).
  - On the inspected path the bound is therefore model calls ≤ `MaxAttempts` × counted requests (≤ 40 with defaults, before any race overshoot).
- **Race size:**
  - The bound is c + N rows when N requests overlap the window between COUNT and commit.
  - The limit value does not cap it; only the overlap does.
  - From c = 0, a burst larger than L is accepted whole.
  - With the in-process `TestServer` the overlap is not deterministic. A test should assert `count ≤ L` and `accepted ≤ L − c` (expected to fail today), not an exact number.
- **Possible fixes (for the plan, not decided here):**
  - serialize per account inside one transaction, with `pg_advisory_xact_lock(hash(account_id))`, `SELECT … FOR UPDATE` on the `asp_net_users` row, or `Serializable` with a retry;
  - or move the check into the database.
  - Any raw-SQL lock call needs a `// barrier-exception:` marker under `BarrierGuardTests`, or must be expressed without raw SQL.
  - The project has no `EnableRetryOnFailure`, so an explicit transaction does not conflict with an execution strategy today.

**Existing limit tests** (`tests/rewise.Tests/ArticleEndpointsTests.cs`):

| Test | Line | Proves |
|---|---|---|
| `Add_over_the_daily_limit_returns_429_and_saves_nothing` | 136-157 | sequential: at L − 1 seeded, one 201, then 429; exactly 2 articles and L requests remain |
| `Requests_older_than_24_hours_do_not_count_towards_the_limit` | 160-169 | rows at −25 h ignored |
| `Another_accounts_requests_do_not_count_towards_the_limit` | 172-182 | per-account scope |
| `Retry_of_a_failed_article_returns_202_…logs_a_retry_request` | 471-487 | a `Retry` row is written |
| `Retry_over_the_daily_limit_returns_429_and_leaves_the_article_failed` | 506-518 | sequential retry 429, article stays `Failed`, count stays L |
| worker caps | `GenerationProcessorTests.cs:87-103,108-123,185-197,201-215` | automatic retries bounded; none asserts "no `GenerationRequest` added by the worker" |

Test control:

- The limit is not overridden in tests: `ApiFactory.cs:44-54` sets connection, OpenAI, `WorkerEnabled=false` and `RetryDelaySeconds=0`, but nothing under `Articles:`. Tests seed L − 1 rows through `SeedRequestsAsync` (`ArticleEndpointsTests.cs:804-817`) at `DateTimeOffset.UtcNow` offsets.
- There is no fake `TimeProvider` for the API, so a boundary test at exactly 24 h is not possible without adding one. It is also not needed for #7.

### Cheapest layer

Both risks: **integration (xUnit + `ApiFactory` + Testcontainers Postgres)**, over HTTP with a DB re-read.

- **#5:** a DbContext-level test cannot catch a handler that turns a raw id into a new row (the FK hole above).
- **#7:** the race lives between two statements over a real connection pool. SQLite or in-memory would not reproduce Read Committed. Parallel `HttpClient` calls against one `ApiFactory` are enough. Per-request scopes give separate `DbContext`s and connections.

### Hot-spot evidence check

`Data` (21) and `Api` (16) are accurate pointers, but not equally so:

- The #5 code is sound. The churn reflects slices adding entities, and every slice added two-account tests with it.
- The #7 defect sits in `Api/ArticleEndpoints.cs`, where churn hit it. It was never flagged, because nothing in the plans named concurrency (Historical Context).

## Code References

- `Program.cs:189,193`: `/health`; the `/api` group with authorization and `CurrentAccountFilter`
- `Api/CurrentAccountFilter.cs:16-26`: anonymous skip; account id from the claim
- `Data/RewiseDbContext.cs:176,178-181`: query filter, FK, index, `AccountId` concurrency token
- `Data/RewiseDbContext.cs:200-233`: `EnforceAccountBarrier` (write side)
- `Data/RewiseDbContext.cs:85,87,95,122,133-137`: plain FKs, limit index, answer composite FK
- `Api/ArticleEndpoints.cs:100-125`: add, count-then-insert
- `Api/ArticleEndpoints.cs:254-309`: retry (filtered load, 409, count, `Retry` row, `xmin` 409)
- `Api/ArticleEndpoints.cs:311-367`: exclusion (tracked filtered load)
- `Api/ArticleEndpoints.cs:378-382`: `CountRecentRequestsAsync`
- `Api/TestSessionEndpoints.cs:62-144`: start a test (filtered article; unique-index race handling)
- `Api/TestSessionEndpoints.cs:147-240`: start a session (open first, pool through filtered sets)
- `Api/TestSessionEndpoints.cs:256-363`: answer (filtered test → 404; foreign or outside `questionId` → 400)
- `Generation/GenerationProcessor.cs:33-34,73-75,162`: the only `IgnoreQueryFilters`; attempt cap
- `tests/rewise.Tests/BarrierGuardTests.cs:11-17,52-58`: what the guard scans and skips
- `tests/rewise.Tests/ApiFactory.cs:44-54`: test host settings (no `Articles:` override)

## Architecture Insights

- The barrier has three layers: the read filter, the `SaveChanges` stamp/guard, and the `AccountId` concurrency token. On top of that, the handler convention is to resolve every referenced id through a filtered set before writing. The convention is the layer a new endpoint can silently skip. The plain FKs do not back it up.
- Concurrency elsewhere is decided by the database (partial unique indexes for tests and sessions, `RewiseDbContext.cs:99-112`; `xmin` for articles and tests). The daily limit is the one invariant decided by an application-side read. That explains why it is the one that races.

## Historical Context (from prior changes)

- `context/archive/2026-09-30-*` and the S-02 plan: `article-paste-question-generation/plan.md:127,130,330` and `plan-brief.md:28,70`, as reported by the limit worker. I did not re-open them; paths are as reported. These specify count-then-insert in "one SaveChanges". The race is neither mentioned nor knowingly accepted. **Supported** for the count/insert design; **silent** on concurrency.
  - The same plan at `:137` intended a `UseSetting` for a lower limit in tests. **Contradicted** by the code: `ApiFactory.cs:44-54` has none.
- `context/foundation/roadmap.md:260` (open question 12): "429, zanim cokolwiek zostanie zapisane" ("429 before anything is saved"). **Supported** for sequential calls (`ArticleEndpoints.cs:101-105`); **contradicted** under parallel calls (each accepted overshoot request saves an article).
- `context/foundation/lessons.md`, "Bypassing the account barrier…": still accurate; `BarrierGuardTests` enforces it.
- `context/foundation/test-plan.md` §2 #7 rates Likelihood as Low. That holds for an honest user. For a scripted client it is high, because the code has no guard against the race.

## Related Research

- `context/archive/2026-10-05-testing-selection-signal-integrity/research.md`: Phase 2. Same test infrastructure (`ApiFactory`, `CreateCallerAsync`, `SeedArticleAsync`, `SeedAnswersAsync`).

## Open Questions

1. **#7 fix vs acceptance (author's decision, blocks the plan).** A correct parallel test fails today. Options:
   - (a) fix in this change: per-account serialization in `CreateAsync` and `RetryAsync`; advisory lock, row lock or Serializable;
   - (b) accept the overshoot, mark the parallel test as a documented known gap, and tie the fix to F-01 (when the public address makes the scripted-client case real).
   - Test-plan principle 1 and the phase goal ("limit generowania jest szczelny", "the generation limit is airtight") point to (a).
2. **Registry shape for G2:** what one entry declares (method + pattern + expectation kind), and whether the generic cross-account probe is data-driven over the registry or stays per route in the existing test classes.
3. **Multi-account cost (outside #7's scope).** With open registration, the per-account limit multiplies by the number of accounts. The test plan already routes this to F-01 (rate limiting per IP on `/api/auth/*`, `context/deployment/deploy-plan.md` banner). It is not tested here.
4. **Unverified:** the parallel overshoot is inferred from reading the code. No concurrent request was run in this research.
