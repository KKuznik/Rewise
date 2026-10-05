---
date: 2026-10-05T10:22:03+02:00
researcher: Claude (Opus 5.5) for konrad.kuznicki
git_commit: 6099282
branch: main
repository: rewise (local, no remote)
topic: "Ground rollout Phase 2 of test-plan.md — risks #2 (post-add signal integrity) and #6 (answer-key leak)"
tags: [research, testing, post-add, FR-008, FR-011, answer-key, Sessions, Api, Data]
status: complete
last_updated: 2026-10-05
last_updated_by: Claude (Opus 5.5)
---

# Research: Integralność sygnału doboru (test-plan Phase 2, risks #2 and #6)

**Date**: 2026-10-05T10:22:03+02:00
**Researcher**: Claude (Opus 5.5) for konrad.kuznicki
**Git Commit**: 6099282 (working tree has uncommitted `context/foundation/test-plan.md` and this change folder)
**Branch**: main
**Repository**: rewise (local only)

## Research Question

Ground rollout Phase 2 of `context/foundation/test-plan.md`. For risk #2 (post-add answers silently feed FR-011, or the post-add flag is set wrongly — from the request, on a non-first test, in a session) and risk #6 (the correct option reaches the browser before the question is answered): find the real failure path in code, verify or correct the risk-response guidance, locate the existing tests, and name the cheapest useful test layer. Avoid the oracle problem (#2) and the single-field-name check (#6).

## Summary

**Risk #2 — the production design is sound; the gaps are in what the tests prove, not in the code.**

- The flag is decided in exactly two places in the inspected app code: `StartAsync` (`Api/TestSessionEndpoints.cs:89`, `isPostAdd = !AnyAsync(any test of this article)`) and `StartSessionAsync` (`:203`, constant `false`). Every answer copies it from its test (`:333`). No request DTO has a flag field (`SubmitAnswerRequest`, `:11`; both start endpoints take no body), so "the server ignores a client flag" holds by construction — but **no test sends one** (`isPostAdd`, `is_post_add`) to pin it.
- The selector never sees answers. `WeightedSessionQuestionSelector` (`Sessions/WeightedSessionQuestionSelector.cs:146`) and `SessionQuestionWeights` consume only `SessionCandidate` (`Sessions/SessionCandidate.cs:48-53`). Within the inspected app code, `SessionPool.LoadAsync` (`Sessions/SessionPool.cs:12-41`) is the one query that turns answers into the FR-011 signal, and each of its four answer subqueries carries `!a.IsPostAdd` (`:28-35`). The other `db.Answers` reads in app code (`Api/ArticleEndpoints.cs:162-163, 216-217, 233-234`; `Api/TestSessionEndpoints.cs:312, 417`) compute per-test scores for display or answer bookkeeping and do not feed selection. So the guidance's challenge "a filter in one query means a filter in every path" is answered: today there is one path; the realistic regression is **a second path added later** (e.g. a new selection input) or a dropped `!IsPostAdd` in one of the four subqueries.
- The schema backs two of the three flag rules: `ck_test_sessions_session_not_post_add` (session never post-add, `Data/RewiseDbContext.cs` session config) and `ix_test_sessions_article_id_post_add` (at most one post-add test per article). **Nothing in the schema ties `answers.is_post_add` to its test's flag** — that equality rests only on `Api/TestSessionEndpoints.cs:333`.
- Existing coverage is broad (≈20 tests, see Detailed Findings) but has the two weaknesses the test plan predicts: (a) the end-to-end exclusion test `Session_takes_every_weak_question_and_ignores_post_add_errors` (`tests/rewise.Tests/CrossLibrarySessionEndpointsTests.cs:245`) derives "all 7 + exactly 3 of 8" from the 7/3 selector split — an oracle tied to selector configuration; (b) `SessionPoolTests` exercise rows written by `ApiFactory` seed helpers that set `IsPostAdd` themselves (`tests/rewise.Tests/ApiFactory.cs:226, 253, 294, 354`), not answers written by the answer endpoint.
- **Oracle-free design available:** a metamorphic/differential test — adding post-add answers (via the real HTTP flow) must leave the `SessionCandidate` list for those questions **identical** to the same account state without them. That is the PRD rule ("post-add answers do not count") stated as an invariance, needing no weight or split arithmetic. The seam to observe the selector's input through the real endpoint exists: tests already replace `ISessionQuestionSelector` via `ConfigureTestServices` (`CrossLibrarySessionEndpointsTests.cs:204-207`), so a capturing selector can record the exact candidates `POST /api/sessions` passes.

**Risk #6 — no leak today; the guards check one field name on some paths and none on others.**

- The key leaves the server only through `TestAnswerResponse.CorrectOptionIndex` (built only when an answer exists, `Api/TestSessionEndpoints.cs:439-441`) and `AnswerResultResponse` (the answer reply, `:362`). `TestQuestionResponse` has no key field (`:17-18`). `ArticleDetailsResponse` and `ArticleSummaryResponse` carry no questions at all (`Api/ArticleEndpoints.cs:22-50`).
- All question-carrying pre-answer responses come from one builder, `LoadStateAsync` (`:386-443`), reached by: `POST /api/articles/{id}/tests` 201 and 200-resume (`:85, 135, 143`), `POST /api/sessions` 201 and 200-resume (`:157, 231, 239`), `GET /api/tests/{id}` (`:252`). So one builder covers five response paths — a test per path is still worth it because the regression is likely to be a new DTO or a second builder, not a change in this one.
- Existing guards (`TestSessionEndpointsTests.cs:197`, `CrossLibrarySessionEndpointsTests.cs:164`, `ArticleEndpointsTests.cs:233, 302, 390`) search for the name `correctOptionIndex`. **Not checked:** POST article-test 201/200 bodies (read only into typed DTOs, which ignore extra fields — `TestSessionEndpointsTests.cs:351-355, 375`), session resume bodies, `GET /api/tests/{id}` for a cross-library session, and any differently named key. Article list/details are already pinned whole-shape by the contract fixtures (`ContractFixtureTests.cs:28-70`, `JsonNode.DeepEquals`); test/session payloads have no fixture (deliberately left to this phase, `context/changes/testing-api-contract-library/plan.md:62`).
- Cheapest whole-shape check: a key-exact allowlist of the test payload (root keys, question keys, `answer` either `null` or exactly `{selectedOptionIndex, isCorrect, correctOptionIndex}`) applied to every one of the five paths, before any answer and after a partial answer. An allowlist catches any new name; a name denylist does not.

**Corrections to the test plan:**

- §2 #6 source says the leak "zdarzyło się raz". It did not happen in a test flow: S-02 impl-review F5 was an OBSERVATION about the deliberate S-02 article-details preview carrying `CorrectOptionIndex` (`context/changes/article-paste-question-generation/reviews/impl-review.md:81-89`); S-03 removed it. Likelihood "Medium" is still defensible (a reused DTO would leak), but the evidence is "near miss", not "incident".
- §2 hot-spot evidence for #6 should include `Api/TestSessionEndpoints.cs` (`LoadStateAsync`) — the only place the pre-answer shape is built. `Sessions`/`Data` are correct for #2.
- The guidance line "serwer ignoruje flagę post-add z żądania" is correct as intent, but there is no binding to ignore; the test is "an extra JSON field changes nothing", relying on System.Text.Json's default of skipping unmapped members (no `ConfigureHttpJsonOptions`/`UnmappedMemberHandling` found in `Program.cs`).

## Detailed Findings

### #2 — where the flag is set

- `Api/TestSessionEndpoints.cs:82-86` — an open test is resumed before anything is decided; resuming never creates a test.
- `:88-89` — `var isPostAdd = !await db.TestSessions.AnyAsync(s => s.ArticleId == article.Id, ...)`: post-add iff the article has no test of any kind (completed or not).
- `:123-141` — a concurrent start losing `ix_test_sessions_article_id_post_add` / `ix_test_sessions_article_id_open` returns the winner's test, so a race cannot produce a second test without the flag (comment `:131`).
- `:199-206` — a cross-library session: `ArticleId = null`, `IsPostAdd = false` "a constant, never from the request".
- `:326-335` — `Answer.IsPostAdd = session.IsPostAdd`, from the tracked session row loaded by id at `:274`.
- `Api/TestSessionEndpoints.cs:11` — `SubmitAnswerRequest(Guid? QuestionId, int? SelectedOptionIndex)`; `StartAsync`/`StartSessionAsync` bind no body (`:62-63, 147-152`).

### #2 — schema guarantees

- `Data/RewiseDbContext.cs` (TestSession config): unique partial index `ix_test_sessions_article_id_post_add` (`HasFilter("is_post_add")`), `ix_test_sessions_article_id_open`, `ix_test_sessions_account_id_open_session`, check `ck_test_sessions_session_not_post_add` = `article_id IS NOT NULL OR NOT is_post_add`.
- Answer config: `IsPostAdd` required (no default — `MigrationTests.cs:34` checks NOT NULL and no default); composite FK `(test_session_id, question_id)` → `test_session_questions`; index `(account_id, question_id, is_post_add)`. No constraint relates `answers.is_post_add` to `test_sessions.is_post_add`.

### #2 — paths that feed FR-011

- `Sessions/SessionPool.cs:19-25` — pool membership: question of a `Ready`, not-excluded article with a **completed post-add test**. Post-add here gates membership, not weight (consistent with S-06 review; see Historical Context).
- `:26-39` — `CountedAnswers`, `CountedIncorrect`, `LastAnsweredAt`, `LastAnswerIncorrect`; all four subqueries filter `!a.IsPostAdd`.
- `Api/TestSessionEndpoints.cs:164, 196` — the endpoint passes `pool` straight to `selector.Select`; no other input.
- `Sessions/SessionQuestionWeights.cs:76-100`, `WeightedSessionQuestionSelector.cs:146-182` — pure over `SessionCandidate`; no data access.
- Non-feeding answer reads (inspected): `Api/ArticleEndpoints.cs:162-163, 216-217, 233-234` (per-test correct/incorrect counts for summaries), `Api/TestSessionEndpoints.cs:312-316` (already-answered check), `:417-421` (test state).
- Inspected scope for "one path": `grep` for `.Answers`, `IsPostAdd`, `CorrectOptionIndex` over all `*.cs` outside `tests/`, `bin/`, `obj/`, migration designers/snapshot.

### #2 — existing tests (from the coverage sweep)

Flag set by the server, first test only:
- `TestSessionEndpointsTests.cs:17` first start → post-add (response and DB).
- `:58` second test not post-add; DB answers of test 1 all `true`, of test 2 all `false` (`:79-80`) — the one test linking the answer endpoint's copy to both values.
- `:84` excluded article test after a seeded post-add; calls `SessionPool.LoadAsync` → `CountedAnswers == 1` (`:109-111`) — the only test that connects endpoint-written answers to `LoadAsync`.
- `:115` interrupted post-add test is resumed, never replaced; `:318` two concurrent starts share one post-add test; `:230` saved answer has `IsPostAdd == true`.
- `ArticleEndpointsTests.cs:421` (+ helper `:776-785`).
- `TestSessionIsolationTests.cs:82` (second post-add rejected by index), `:182` (check constraint rejects post-add session).

Session never post-add:
- `CrossLibrarySessionEndpointsTests.cs:164, 339, 384, 500`.

Exclusion from the signal:
- `SessionPoolTests.cs:18, 37, 70, 87, 111, 149` — seeded rows; expected values hand-computed from the rule.
- `CrossLibrarySessionEndpointsTests.cs:245` — end to end through the real selector; oracle "7 weak + exactly 3 of 8" tied to `WeakQuestionShare = 0.7` and size 10.
- `WeightedSessionQuestionSelectorTests.cs`, `SessionQuestionWeightsTests.cs` — no post-add concept (they cannot, by design).

Gaps:
1. No request carries `isPostAdd`/`is_post_add` (start bodies are `content: null`, `TestSessionEndpointsTests.cs:360`; answer bodies only `{questionId, selectedOptionIndex}`, `:363`).
2. No test of the invariant "answer flag = its test's flag" on a cross-library session through the endpoint beyond `:384` (which asserts all `false`), and no schema guard.
3. History tests use seed-helper rows; only `:84` uses endpoint-written answers, and only for `CountedAnswers`.
4. The end-to-end exclusion oracle depends on selector configuration.

### #6 — where the pre-answer shape is built

- `Api/TestSessionEndpoints.cs:13-18` — `TestAnswerResponse(SelectedOptionIndex, IsCorrect, CorrectOptionIndex)`; `TestQuestionResponse(QuestionId, Position, Text, Options, Answer?)`.
- `:22-31` — `TestSessionResponse(Id, ArticleId, ArticleTitle, IsPostAdd, StartedAt, CompletedAt, CorrectCount, IncorrectCount, Questions)`.
- `:409-415` — the projection reads `question.CorrectOptionIndex` for every question (needed for answered ones); `:439-441` emits it only inside `Answer` when an answer exists. The key is in memory for every question — the leak surface is this one ternary.
- `:362` — `AnswerResultResponse` returns `CorrectOptionIndex` for the question just answered (by design, after the answer).
- `Api/ArticleEndpoints.cs:36-50` — details "No questions: the answer key leaves the server only through an answered test question".
- Option order: `Generation/QuestionSetValidator.cs:62-74` shuffles options (Fisher–Yates) and remaps the index, called from `GenerationProcessor.cs:85`, so the key is not positional for generated questions. Positional leakage is out of this phase's scope (covered by `QuestionSetValidatorTests`, not re-verified here); note that the `ApiFactory` seed convention `position % 4` makes the key predictable in test data only.

### #6 — existing tests and gaps

Covered (name check `correctOptionIndex`):
- `TestSessionEndpointsTests.cs:197` — GET article test before/after one answer, question level (`:205-226`).
- `CrossLibrarySessionEndpointsTests.cs:164` — POST /api/sessions 201, question level (`:184-188`).
- `ArticleEndpointsTests.cs:233, 302, 390` (+ `AssertNoQuestionsOrAnswerKey`, `:768-773`) — raw body string, details and list.
- Contract fixtures pin article list/details/409/open-session whole-shape (`ContractFixture.cs:47-53`).

Not covered:
1. POST `/api/articles/{id}/tests` 201 and 200 (resume) — typed DTO only.
2. POST `/api/sessions` 200 (resume) — typed DTO only (`CrossLibrarySessionEndpointsTests.cs:135, 315, 359`).
3. GET `/api/tests/{id}` for a session.
4. Root-level and differently named keys; `isCorrect` or `answer` populated before answering is checked only on GET article test.

## Code References

- `Api/TestSessionEndpoints.cs:11` — answer request, no flag
- `Api/TestSessionEndpoints.cs:88-89` — first-test rule
- `Api/TestSessionEndpoints.cs:199-206` — session constant `false`
- `Api/TestSessionEndpoints.cs:326-335` — answer copies the flag
- `Api/TestSessionEndpoints.cs:386-443` — `LoadStateAsync`, the only pre-answer question builder
- `Sessions/SessionPool.cs:19-39` — pool + counted history, `!IsPostAdd` ×4
- `Sessions/SessionCandidate.cs:48-53` — the selector's only input
- `Data/RewiseDbContext.cs` (TestSession/Answer config) — indexes, check constraint, composite FK
- `Program.cs:78` — `ISessionQuestionSelector` singleton (replaceable in tests)
- `tests/rewise.Tests/CrossLibrarySessionEndpointsTests.cs:204-207` — selector replacement seam
- `tests/rewise.Tests/ApiFactory.cs:183-357` — seed helpers that set `IsPostAdd` directly

## Architecture Insights

- **Single choke points:** one signal query (`SessionPool.LoadAsync`), one pre-answer builder (`LoadStateAsync`), two flag writers (`StartAsync`, `StartSessionAsync`) plus one copy (`AnswerAsync`). Phase 2 tests should pin the behavior at the HTTP boundary so that a second path added later is caught, rather than unit-testing these functions again.
- **Cheapest useful layer: integration (Testcontainers + `WebApplicationFactory`)**, as the plan says. Both risks need the real DB filters and the real JSON serializer; nothing here needs a browser. Contract fixtures are not the right tool for #6 — test payloads carry random ids/timestamps/shuffled order, and an allowlist is cheaper than normalizing them.
- **Oracle-free patterns for #2:**
  1. *Invariance:* account A takes post-add test (all wrong) then a later test; account B identical state minus post-add answers is not reachable through HTTP (post-add is mandatory for pool membership), so compare instead: candidates captured before vs after the post-add answers are written, or candidates for questions whose only answers are post-add equal "never answered" (`CountedAnswers 0, LastAnsweredAt null, LastAnswerIncorrect false`) — the PRD rule, not the selector's.
  2. *Capture at the selector boundary:* a recording `ISessionQuestionSelector` registered via `ConfigureTestServices` sees exactly what `POST /api/sessions` would feed FR-011 — no weights, no shares in the assertion.
  3. *Ignored request field:* send `{ "isPostAdd": true }` / `{ "isPostAdd": false }` / `{ "is_post_add": ... }` on article-test start, session start and answer; assert the stored test and answer flags equal the rule (first test true, later false, session false).
- **Whole-shape for #6:** a reusable assertion over `JsonElement` — exact key set at root and per question; `answer` is `null` for every unanswered question; no property anywhere whose name matches `/correct|key|solution/i` except root `correctCount`/`incorrectCount` and `answer.correctOptionIndex`/`answer.isCorrect` of answered questions. Run it on all five paths.

## Historical Context (from prior changes)

- `context/archive/2026-09-30-post-add-article-test/plan.md:27, 68, 78, 123, 125` — flag on `answers` (not only on the test) because FR-011 filters answers; copied from the test, never from the request; no default "default ukrywałby pominięcie". Supported by current code.
- `context/archive/2026-09-30-cross-library-session/plan.md:12, 99, 111` — the check constraint was added because nothing in the DB prevented a post-add session. Supported.
- `context/archive/2026-09-30-adaptive-question-selection/plan.md:46, 150, 241` — "liczona odpowiedź" = `is_post_add = false`; one query with the filter in every subquery; the 7+3 guard test. Supported; the 7+3 oracle is the selector-coupled one flagged above.
- `context/archive/2026-09-30-adaptive-question-selection/reviews/impl-review.md:38-44` — Fix B for F1 rejected because it would feed post-add timing into the signal. Supported (code uses only counted answers for time factor).
- `context/archive/2026-09-30-post-add-article-test/reviews/impl-review.md:52-60` — F3: post-add means "first test", not "right after adding"; accepted, roadmap note. The test plan's wording ("only the first test of an article is post-add") matches the code, not the stricter PRD phrasing.
- `context/changes/article-paste-question-generation/reviews/impl-review.md:81-89` — S-02 F5: preview DTO carried `CorrectOptionIndex`; "FIXED" by roadmap notes; actual removal in S-03 (`post-add-article-test/plan.md:135`). The test plan's "zdarzyło się raz" is partial: a key did reach a response, but only in the intentional preview, not before an answer in a test.
- `context/changes/testing-api-contract-library/plan.md:62` — test/answer payload fixtures deliberately left to Phase 2.
- Roadmap S-06 risk: "pominięcie filtra nie rzuca błędu, tylko po cichu psuje sygnał, więc wymaga testu, nie przeglądu". Still the core reason for this phase.

## Related Research

- `context/archive/2026-09-30-adaptive-question-selection/` (plan, reviews)
- `context/changes/testing-api-contract-library/plan.md`

## Open Questions

1. **Schema guard for answer/test flag equality?** A composite FK or trigger tying `answers.is_post_add` to `test_sessions.is_post_add` would make the copy at `Api/TestSessionEndpoints.cs:333` unbreakable. It is a migration (product/architecture decision, not a test); the plan should decide whether Phase 2 stays test-only (test-plan scope says tests) and record it as a possible follow-up.
2. **Keep or replace the 7+3 oracle** in `CrossLibrarySessionEndpointsTests.cs:245`? It still catches a dropped filter; the plan may keep it and add the selector-independent capture test, rather than rewrite it.
3. **Should the existing name-based leak checks be refactored onto the new whole-shape assertion**, or left and supplemented? Low cost either way; a planning choice.
