<!-- IMPL-REVIEW-REPORT -->
# Implementation Review: Wyłączenie artykułu z losowania

- **Plan**: context/changes/exclude-article-from-draw/plan.md
- **Scope**: Full plan
- **Reviewed phases**: 1, 2, 3
- **Date**: 2026-10-01
- **Verdict**: APPROVED
- **Findings**: 0 critical, 2 warnings, 2 observations

## Verdicts

| Dimension | Verdict |
|-----------|---------|
| Plan Adherence | PASS |
| Scope Discipline | PASS |
| Safety & Quality | WARNING |
| Architecture | PASS |
| Pattern Consistency | WARNING |
| Success Criteria | PASS |

Plan adherence: every planned change and every named test exists and matches the plan (no DRIFT, no MISSING). The documented adaptations are `class="start-test"`, the sentence list in `startSessionFailure`, the local `SeedQualifyingArticleAsync` and the 401 case for PUT. "What We're NOT Doing" was respected.

Tenancy barrier and the worker race:
- PUT goes through the filtered, tracked `db.Articles` and `SaveChanges`. There is no `ExecuteUpdate` and no `IgnoreQueryFilters`, and `ArticleIsolationTests` covers both directions.
- The `Ready`-only guard is enough, because nothing takes an article out of `Ready` (the worker picks up `Queued` or a stale `Generating`, and retry only works from `Failed`).

Success criteria, run again during the review:
- `dotnet build` and `dotnet test` (198/198) pass.
- Frontend: `npm test` (178/178), `npm run lint` and `npm run build` pass.
- `dotnet ef database update` could not run during the review. The running API (`rewise.exe`) holds `bin\Debug\net8.0`, so the tool's build cannot finish. The migration was applied in phase 1 (`dotnet ef database update`, row 1.2).
- The `dotnet` build and tests ran with an alternative `OutDir` in `obj/` for the same reason.
- All manual rows (1.5, 2.3, 3.5–3.8) were confirmed by the author.

## Findings

### F1 — Stale button label after exclusion on the article screen

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: web/src/app/article/article.ts:132-136
- **Detail**: After a 204, `toggleExclusion()` sets `togglingExclusion(false)` and only then calls `watch()`. Until the GET returns, the button is enabled and still shows the old state. A quick second click sends the same value (`!current.excluded` computed from the stale state), so the server answers with an idempotent 204 and the intended undo silently does nothing until the re-read arrives.
- **Fix**: On 204, set `article` optimistically to `{ ...current, excluded: !current.excluded }` before calling `watch()`, as the list does when it replaces a row.
- **Decision**: FIXED — on a 204, `article` is set optimistically before `watch()`; the spec in article.spec.ts checks the label before the re-read.

### F2 — In-place row update on the list can be overwritten by an earlier `loadArticles()`

- **Severity**: ⚠️ WARNING
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Safety & Quality
- **Location**: web/src/app/library/library.ts:126-131, :152 (`loadArticles`)
- **Detail**:
  - `toggleExclusion` replaces the row in `articleList` after a 204.
  - A `loadArticles()` started earlier (another row's 404/409 or a test-start 404) whose GET was answered before the PUT committed, but which arrives after the 204, sets the list with the old `excluded`.
  - Overlapping `loadArticles()` calls are not cancelled, so the last response to arrive wins, not the newest one.
  - Rare, and it corrects itself on the next reload.
- **Fix**: In `loadArticles()`, keep one subscription and cancel the previous one before starting a new one, following the `watching` pattern in `article.ts`.
  - Strength: Removes this race and the general "older GET overwrites newer" problem for every list reload; it is the same pattern the article screen already uses.
  - Tradeoff: Changes shared list-loading code (start test, toggle); needs one spec for the cancellation.
  - Confidence: MED — it fixes reload versus reload; the case where the in-flight GET read pre-PUT state stays theoretically possible, but the next action corrects it.
  - Blind spot: The time between the GET read in the database and the PUT commit was not measured; in practice it is milliseconds.
- **Decision**: FIXED — `loadArticles()` keeps one subscription (`listing`) and cancels the previous one; after a 204, a reload still in flight is started again (new GET after the PUT commit). This also closes the GET-before-PUT case; new spec in library.spec.ts.

### F3 — Stale comment in the `ExcludeAsync` test helper

- **Severity**: 💬 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: tests/rewise.Tests/CrossLibrarySessionEndpointsTests.cs:551-552
- **Detail**: The comment says "the exclusion endpoint comes in a later phase of S-07"; the endpoint has existed since p2 (f04e35e). The helper itself (writing as the owner through a tracked entity) is correct.
- **Fix**: Change the comment to say that the helper seeds the state directly, and that the endpoint is covered by `ArticleEndpointsTests`.
- **Decision**: FIXED — the comment now points to `ArticleEndpointsTests` for the endpoint.

### F4 — The rollback runbook does not mention `AddArticleDrawExclusion`

- **Severity**: 💬 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: context/deployment/deploy-plan.md (section "Rollback")
- **Detail**: `Down` of the migration drops `excluded_from_draw_at`, so rolling the schema back below it silently brings every excluded article back into the draw (the answer history survives). The runbook has a similar warning for `AddTestSessions`, but not this one.
- **Fix**: Add one sentence next to the `AddTestSessions` warning: rolling back below `AddArticleDrawExclusion` loses the exclusion state (not the history).
- **Decision**: FIXED — sentence about `AddArticleDrawExclusion` added in deploy-plan.md, section "Rollback".
