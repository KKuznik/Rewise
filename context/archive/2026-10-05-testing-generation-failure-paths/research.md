---
date: 2026-10-05T11:53:59+02:00
researcher: Claude (Opus 5.5) for konrad.kuznicki
git_commit: 6703226
branch: main
repository: rewise (local, no remote)
topic: "Ground rollout Phase 4 of test-plan.md — risk #4 (a failed generation loses the article or strands it in Queued/Generating)"
tags: [research, testing, FR-007, Generation, lease, retry, xmin, OpenAI]
status: complete
last_updated: 2026-10-05
last_updated_by: Claude (Opus 5.5)
---

# Research: Ścieżki awarii generowania (test-plan Phase 4, risk #4)

**Date**: 2026-10-05T11:53:59+02:00
**Researcher**: Claude (Opus 5.5) for konrad.kuznicki
**Git Commit**: 6703226 (working tree has uncommitted `context/foundation/test-plan.md`, `.claude/prompts/m3l2-ad-hoc-testing.md` and this change folder)
**Branch**: main
**Repository**: rewise (local only)

## Research Question

Ground rollout Phase 4 of `context/foundation/test-plan.md` (§2 risk #4, §2 Risk Response Guidance row #4).

- **Prove:** after any model failure the article still exists with its content and ends in `Failed` or `Ready`; nothing hangs once the lease has passed; a retry does not duplicate questions.
- **Challenge:** "201 on add means the content is safe".
- **Avoid:** a test that covers only the fake generator's happy path.
- **Ground:** the order save → model call; the lease; the attempt count; the retry delay; the race on the row version.

## Summary

**The production code closes risk #4 on every path I inspected. The coverage gaps are in what the fake generator can simulate, not in the state machine.**

1. **The order "save, then call the model" holds, and 201 really does mean committed.**
   - `CreateAsync` saves the article as `Queued` together with its `GenerationRequest`, commits the transaction, and only then returns `Created` (`Api/ArticleEndpoints.cs:130-133`).
   - The endpoint never calls the model (`Api/ArticleEndpoints.cs:57`).
   - The worker only reads `Content` (`Generation/GenerationProcessor.cs:80,84`), and no failure path writes `Content` (`GenerationProcessor.cs:159-180`).
   - The challenge's weak spot is the other direction. A missing 201 does not mean "not saved": if the client disconnects after the commit, the row exists anyway (inference from the order at `ArticleEndpoints.cs:130-133`).
   - A 201 also does not by itself promise an outcome. `Ready` or `Failed` only arrives if a worker runs (`Program.cs:112`, `Generation:WorkerEnabled`).
   - What is saved is the **trimmed** content (`ArticleEndpoints.cs:86`). "Content intact" in a test means `request.Content.Trim()`.
   - No test asserts that the saved `Content` equals the posted one. `ArticleEndpointsTests.cs:22` checks status, attempts, title and account, not `Content`.
2. **Every non-terminal state has an exit, as long as the worker runs and the database accepts writes.** Each row below is one branch of the pick-up predicate (`GenerationProcessor.cs:36-38`, repeated in `IsClaimable` at `:152-155`).

   | State | When it is picked up |
   |---|---|
   | `Queued`, attempts = 0 | immediately |
   | `Queued`, attempts > 0 | once `UpdatedAt <= now − RetryDelaySeconds` (30 s, `GenerationOptions.cs:259`) |
   | `Generating` | once `GenerationStartedAt < now − LeaseMinutes` (10 min, `GenerationOptions.cs:255`) |

   - A stale `Generating` article that has used all `MaxAttempts` (2, `GenerationOptions.cs:269`) goes to `Failed` with no new call (`GenerationProcessor.cs:65-69`).
   - `Failed` and `Ready` are terminal. Only `POST /retry` leaves `Failed` (`ArticleEndpoints.cs:275-316`).
3. **Exceptions are mapped on three paths, and only one is tested.**
   - **Domain exception:** a `QuestionGenerationException` takes its own category (`GenerationProcessor.cs:87-91`). Tested.
   - **Anything else:** any other exception counts as `Transient` (`:92-99`), unless it is an `OperationCanceledException` *while the host token is cancelled*. That one propagates; the worker breaks its loop and leaves the article in `Generating` for the lease (`GenerationWorker.cs:202-206`).
   - **OpenAI client:**
     - A network timeout (an OCE without our token cancelled) becomes `Transient` (`OpenAiQuestionGenerator.cs:99-104`).
     - HTTP 0/408/429/≥500 become `Transient`, and other statuses (401, 403, 400, …) become `Permanent` (`:90-95`).
     - `HttpRequestException` and `IOException` become `Transient` (`:105-109`).
     - A finish other than `Stop`, a refusal, empty content, bad JSON or no `questions` becomes `InvalidOutput` (`:112-137`).
   - **Tested:** only the scripted `QuestionGenerationException` path. The fake throws only that type, runs synchronously and ignores `ct` (`tests/rewise.Tests/FakeQuestionGenerator.cs:24-36`).
   - **Untested:**
     - the generic `Transient` branch;
     - the timeout-OCE vs shutdown-OCE filter;
     - `OpenAiQuestionGenerator` itself. It never runs in a test: `ApiFactory.cs:55-60` replaces `IQuestionGenerator`, and no test uses a fake `HttpMessageHandler`.
4. **Questions are not duplicated on any inspected path.**
   - **On a failure:** no questions are written (`GenerationProcessor.cs:157-158`).
   - **On success:** questions and `Ready` are written in one `SaveChanges` (`:101-123`).
   - **When a second writer got there first,** the save is dropped instead of merged (`:142-147`). A second writer is either another worker or a manual retry, which bumped `xmin`. Its set shows up as either:
     - `DbUpdateConcurrencyException` on `Article.Version`, which maps to `xmin` (`Data/RewiseDbContext.cs:70`);
     - or the unique index `ix_questions_article_id_position` (`RewiseDbContext.cs:79`).
   - **A manual retry is accepted only from `Failed`** (`ArticleEndpoints.cs:275-280`). A `Failed` article has no questions from that request, because no failure branch writes any.
5. **Existing tests cover the state machine well, but none of them races two real `ProcessNextAsync` calls or cancels the processor mid-call** (14 methods in `GenerationProcessorTests.cs`; table below). The cheapest valuable additions:
   - a fake that can block or throw any exception type and observe `ct`;
   - a real two-processor lease takeover (the slow worker finishes after the lease has expired);
   - shutdown-OCE vs timeout-OCE;
   - generic-exception → `Transient`;
   - content equality after 201 and after each failure;
   - an HTTP-level test of `OpenAiQuestionGenerator`'s status mapping. This one needs a seam, because the `ChatClient` is built inside the constructor (`OpenAiQuestionGenerator.cs:58-62`).
6. **Manual steps 3.5, 3.6 and 4.8 of S-02 are still unchecked and wait for a real key.** They are in `context/changes/article-paste-question-generation/plan.md:385,386,402`, and impl-review F10 accepts them as deferred.
   - They are the "ręczny smoke z kluczem" half of this phase.
   - Step 3.4 (question quality, `plan.md:384`) is a separate open step and is excluded from this phase by test-plan §7.

## Detailed Findings

### Save → model call (challenge: "201 means the content is safe")

- **Validation runs first, then the limit, then the write.**
  - Validation: 400 before any write (`Api/ArticleEndpoints.cs:84-102`).
  - Limit: checked under the per-account advisory lock, 429 before any write (`:104-110`).
  - Write: the article (`Queued`, attempts 0) and the `GenerationRequest(Add)` go in one `SaveChanges` (`:112-130`), then `CommitAsync` (`:131`), then `Created` (`:133`). A 201 is therefore sent only after the commit.
- **Content is stored trimmed** (`:86`, `:115`).
- **The worker's content handling.** It reads `article.Title` and `article.Content` and passes them to the generator (`GenerationProcessor.cs:84`). Its own comment says the content is "only read, never changed" (`:80`). `RecordFailureAsync` writes only `GenerationStatus`, `GenerationError`, `GenerationStartedAt` and `UpdatedAt` (`:164-171`).
- **Retry resets only generation fields** (`ArticleEndpoints.cs:291-296`), with the comment "the content is never touched".
- **Gap (verified absent in the inspected test):** `ArticleEndpointsTests.cs:22` does not compare the saved `Content` with the posted text. Two processor tests assert "content kept": `GenerationProcessorTests.cs:87` (2× Transient → Failed) and `:108` (Permanent → Failed). The `InvalidOutput` theory at `:131` does not.

### Pick-up, lease, attempts, retry delay

- **Pick-up.** The query crosses accounts with a marked `IgnoreQueryFilters` and reads only `(Id, AccountId)` (`GenerationProcessor.cs:32-42`). It is ordered by `UpdatedAt` then `Id` (`:39-40`).
  - The article is then reloaded through the barrier under the owner's account, and the predicate is checked again in memory (`:51-61`). If the state changed in between, the call returns `true` without touching anything (`:57-61`).
- **Claim.** `Generating`, `GenerationStartedAt = now`, `GenerationAttempts++`, saved with the row-version check (`:71-78`). A conflict drops the job (`:133-148`).
- **Retry vs fail** (`RecordFailureAsync`, `:159-180`):
  - The article is re-queued when `category != Permanent && attempts < MaxAttempts`; it then reads as plain `Queued` with error `null` and `GenerationStartedAt = null` (`:162-170`).
  - Otherwise it goes to `Failed` with the category name.
  - The save uses `CancellationToken.None` (`:174`).
- **Exhausted lease** (`:65-69`). A stale `Generating` article with `attempts >= MaxAttempts` becomes `Failed` (`Transient`) without a call. The existing test `GenerationProcessorTests.cs:201` does not assert the error category.
- **Timeout below the lease is enforced at startup** (`Program.cs:105-106`: `OpenAI:TimeoutSeconds < LeaseMinutes*60`; defaults 120 s and 10 min, `appsettings.json:21,27`). It is tested by `GenerationProcessorTests.cs:259` (the test the coverage worker listed as `A_model_timeout_not_shorter_than_the_lease_stops_startup`; it has no `public async Task` signature, so the grep of async methods did not list it).
  - Consequence: under the default settings a live call to `OpenAiQuestionGenerator` ends (with an answer or a timeout) before another worker can treat its lease as stale.
  - That does not hold for an arbitrary `IQuestionGenerator`. The fake in a test can block past the lease, and that is exactly what a takeover test needs.

### Shutdown and restart mid-call

- **What shutdown does.** The worker passes `stoppingToken` into the processor (`GenerationWorker.cs:200`), and the processor passes it into the generator (`GenerationProcessor.cs:84`).
  - An OCE with that token cancelled skips the generic catch (filter at `:92`) and propagates to the worker, which `break`s (`GenerationWorker.cs:202-206`).
  - The article stays `Generating` with the attempt already counted. After `LeaseMinutes` the next run picks it up: a new call if attempts < max (`GenerationProcessorTests.cs:185` tests the aftermath), otherwise `Failed` without a call (`:201`).
- **Saves during shutdown.** The success and failure saves use `CancellationToken.None` (`GenerationProcessor.cs:120,174`), so a paid answer that has already arrived is still written while the host stops. This is impl-review F3 of S-02, fixed. By that review's own note it is untested: "zatrzymanie hosta w trakcie zapisu nie jest deterministyczne w teście".
- **Not deterministically testable vs testable.** The *save-during-stop* part is the non-deterministic one. The *call-cancelled-by-host* part is deterministic with a fake that awaits `Task.Delay(Infinite, ct)` and a `CancellationTokenSource` cancelled by the test.
  - Expected: `ProcessNextAsync` throws OCE; the row is `Generating`, attempts 1, content unchanged, 0 questions.
  - Then move `GenerationStartedAt` back past the lease → the next call → `Ready`.
- **What "nothing hangs after the lease" means in practice.** After a real restart the user waits up to `LeaseMinutes` (10 min) before the article moves (`GenerationOptions.cs:253-255`).
  - This is by design (plan S-02 `plan.md:48`). The NFR only requires "visible progress" and "can come back later".
  - The frontend keeps showing the generating stage while it polls (CLAUDE.md, `Articles.watch` every 2 s until `Ready`/`Failed`).

### Exception mapping

| Source | Mapped to | Anchor | Tested? |
|---|---|---|---|
| `QuestionGenerationException(c)` from the generator | `c` | `GenerationProcessor.cs:87-91` | yes — `GenerationProcessorTests.cs:61,87,108,131` |
| validator rejects the set | `InvalidOutput` | `QuestionSetValidator.cs:16-77` (throws `QuestionGenerationException`) | yes — `:131`, `QuestionSetValidatorTests.cs` |
| any other exception, or OCE with the host token **not** cancelled | `Transient` | `GenerationProcessor.cs:92-99` | **no** |
| OCE with the host token cancelled | propagates; article stays `Generating` | `GenerationProcessor.cs:92`, `GenerationWorker.cs:202-206` | **no** |
| OpenAI `ClientResultException` 0/408/429/≥500 | `Transient` | `OpenAiQuestionGenerator.cs:90-93` | **no** |
| OpenAI `ClientResultException` other status (401 bad key, 403, 400, …) | `Permanent` | `:94` | **no** (manual 3.5) |
| OCE from the client's `NetworkTimeout` (ours not cancelled) | `Transient` | `:99-104` | **no** |
| `HttpRequestException` / `IOException` | `Transient` | `:105-109` | **no** |
| finish ≠ `Stop`, refusal, empty, bad JSON, no `questions` | `InvalidOutput` | `:112-137` | **no** |

- **Unverified:** the exact exception type OpenAI SDK 2.14.0 (`rewise.csproj:21`) throws when `NetworkTimeout` fires. The code assumes an OCE (`OpenAiQuestionGenerator.cs:99-101`). If the SDK wraps a timeout as `ClientResultException` with status 0, it still maps to `Transient` (`:93`). Either way the category is `Transient`, but only an HTTP-level test or the manual smoke would confirm which branch fires.
- **Seam for an HTTP-level test.** `OpenAiQuestionGenerator` builds its `ChatClient` from `OpenAIClientOptions` in the constructor (`:58-62`), and nothing lets a test inject `Transport`. A test needs either an optional constructor parameter or options hook for the transport, or an internal constructor taking a `ChatClient`.
  - This is a production-code change, so it is a planning decision.
  - The alternative is to leave the OpenAI mapping to manual steps 3.5 and 4.8 and test only the processor's generic branches with the fake.

### Duplicates and races

- **One write for questions + `Ready`** (`GenerationProcessor.cs:101-123`), so a save that fails leaves neither. EF wraps a single `SaveChanges` in a transaction.
- **Two writers, guarded on claim, success and failure** (`TrySaveAsync`, `:133-148`):
  - A conflict on `xmin` or on `ix_questions_article_id_position` drops the losing writer.
  - The comment at `:140-141` explains why both: EF inserts the questions before updating the article, so a set another worker already saved trips the unique index first.
- **Existing race coverage simulates the second writer inside the fake's callback:**
  - `GenerationProcessorTests.cs:219`: Ready + 3 questions written, then Transient → stays Ready.
  - `:240`: Ready + 3 written, then success with 5 → keeps 3.
  - **Not covered:**
    - two `ProcessNextAsync` calls racing on the claim of one `Queued` article (expected exactly one model call);
    - a real lease takeover where processor A blocks in the generator past the lease, processor B takes over and finishes, then A's answer arrives (expected: B's set only, `Ready`, attempts 2, A's save dropped);
    - a takeover where B finds attempts exhausted and fails the article while A is still running, then A's success arrives. Expected by code: A's save conflicts on `xmin` (`:142`), so the article stays `Failed` and a paid answer is discarded. That is acceptable under the guardrail, because content is kept and retry is available, but it is worth pinning as observed behaviour.
- **Retry.**
  - `RetryAsync` reads through the barrier, returns 409 unless `Failed` (`ArticleEndpoints.cs:275-280`), resets attempts, error and started-at (`:291-296`), and returns 409 on a concurrency conflict (`:309-315`).
  - Parallel retries of one article: exactly one 202 (`DailyLimitConcurrencyTests.cs:97`, Phase 3).
  - Retry → generate again → exactly 5 questions: `GenerationProcessorTests.cs:313`.

### Inference (not observed): head-of-line on a pre-claim exception

- **The risk.** A non-concurrency exception thrown for the oldest claimable job *before* its claim is saved would recur on every loop, because ordering is by `UpdatedAt` (`GenerationProcessor.cs:39`). That job would stay `Queued` and block other accounts' jobs.
  - Such an exception would come from the load at `:56`, or from a non-concurrency `DbUpdateException` in the claim save at `:75`.
  - On each loop the worker logs it and sleeps 2 s (`GenerationWorker.cs:207-212`).
- **No trigger found.** In the inspected model nothing makes that write fail on data: the claim writes only status, time and attempts (`:71-74`), and no `Article` constraint touches them (`RewiseDbContext.cs:65-75`). A database outage is the realistic case, and then every job waits anyway (impl-review F6, moved to F-01).
- **Recommendation:** leave untested in this phase.

## Code References

- `Api/ArticleEndpoints.cs:76-134` — `CreateAsync`: validate → limit lock → save `Queued` + request → commit → 201
- `Api/ArticleEndpoints.cs:260-317` — `RetryAsync`: `Failed` only, limit, reset, 409 on `xmin` conflict
- `Generation/GenerationProcessor.cs:19-127` — pick-up, claim, generate, save `Ready`
- `Generation/GenerationProcessor.cs:65-69` — exhausted stale `Generating` → `Failed` without a call
- `Generation/GenerationProcessor.cs:87-99` — exception mapping, shutdown-OCE filter at `:92`
- `Generation/GenerationProcessor.cs:133-148` — `TrySaveAsync`, drop on `xmin` / unique-index conflict
- `Generation/GenerationProcessor.cs:159-180` — `RecordFailureAsync`, requeue vs `Failed`, `CancellationToken.None`
- `Generation/GenerationWorker.cs:191-226` — loop, shutdown break, generic catch
- `Generation/GenerationOptions.cs:247-269` — `WorkerEnabled`, `PollIntervalSeconds` 2, `LeaseMinutes` 10, `RetryDelaySeconds` 30, `MaxAttempts` 2
- `Generation/OpenAiQuestionGenerator.cs:58-62` — client built in the constructor (no transport seam), retries off
- `Generation/OpenAiQuestionGenerator.cs:84-137` — HTTP status / timeout / output → category
- `Program.cs:105-106` — startup rule timeout < lease
- `Data/RewiseDbContext.cs:70,79` — `Version` ↔ `xmin`, unique `(article_id, position)`
- `tests/rewise.Tests/ApiFactory.cs:49-60` — worker off, `RetryDelaySeconds=0`, fake generator singleton
- `tests/rewise.Tests/FakeQuestionGenerator.cs:14-36` — per-title script, synchronous, ignores `ct`, throws only `QuestionGenerationException`
- `tests/rewise.Tests/GenerationProcessorTests.cs:36-337` — 14 async test methods plus the startup-rule test at `:259`

### Existing tests (GenerationProcessorTests.cs unless noted)

| Line | Injects | Asserts |
|---|---|---|
| 36 | — | Ready, attempts 1, content kept, 5 questions, owner account |
| 61 | 1× Transient | Queued/attempts 1/0 questions → Ready/attempts 2 |
| 87 | 2× Transient | Failed "Transient", content kept, 2 calls, 0 questions |
| 108 | Permanent | Failed "Permanent" after 1 call, content kept, queue empty |
| 131 | invalid set ×2 (theory) | requeue, then Failed "InvalidOutput", 0 questions (content not asserted) |
| 185 | stale Generating, attempts 1 | Ready, attempts 2 |
| 201 | stale Generating, attempts = max | Failed, 0 calls, content kept (category not asserted) |
| 219 | second writer inside the callback, then Transient | stays Ready, 3 questions |
| 240 | second writer inside the callback, then success | keeps 3 questions |
| 259 | lease 2 min, timeout 120 s | startup `OptionsValidationException` |
| 273 | retry delay 30 s | not picked before, picked after |
| 297 | fresh Generating | untouched |
| 313 | Permanent → POST retry | 202, Ready, attempts 1, 5 questions |
| 337 | real worker on | 201 → Ready (happy path) |
| `ArticleEndpointsTests.cs:22,456,471,490,506` | add / retry Queued / retry Failed / foreign / over limit | 201 Queued (no content check) / 409 / 202 content kept / 404 / 429 |

## Architecture Insights

- **The state lives on the article** (`GenerationStatus`, `GenerationAttempts`, `GenerationStartedAt`, `GenerationError`; `Data/Article.cs:15-24`). There is no job table, so every failure mode is an observable row state. A test can assert the whole risk on one row plus its questions count.
- **The row version is the only coordination mechanism** (single-worker assumption, `GenerationWorker.cs:187`). F-01 replaces the worker with a Container Apps Job calling the same `GenerationProcessor`, so tests written against `ProcessNextAsync` keep their value after F-01 (`GenerationProcessor.cs:8-10`).
- **Time is moved by rewriting `GenerationStartedAt`/`UpdatedAt` in the database, not with a fake `TimeProvider`.** This is the established pattern in `GenerationProcessorTests.cs:185,273`. `Program.cs:63` registers `TimeProvider.System` with `TryAdd`, so a fake clock could be injected, but the existing pattern works.

## Historical Context (from prior changes)

- **`context/changes/article-paste-question-generation/plan.md`** (S-02, not archived, `change.md` status `impl_reviewed`):
  - `:47`: the article is saved `Queued` in `POST` before anything calls the model. Supported (`ArticleEndpoints.cs:130-133`).
  - `:48`: lease pick-up. Supported (`GenerationProcessor.cs:38`).
  - `:177`: 429/5xx/timeout → Transient, bad JSON → InvalidOutput, 401/403/400 → Permanent. Supported (`OpenAiQuestionGenerator.cs:90-137`).
  - `:195`: "`GenerationAttempts < 2`". Partial: the code uses the option `MaxAttempts` (`GenerationProcessor.cs:162`), default 2.
  - The plan body predates the review fixes: no retry delay, no `xmin`, no timeout-vs-lease rule, no exhausted-lease rule. Use CLAUDE.md and the code instead.
- **`context/changes/article-paste-question-generation/plan.md:385,386,402`:** manual steps 3.5 (bad key → `Failed`, content kept, no content or key in the log), 3.6 (restart during `Generating` → finishes after the lease) and 4.8 (`Failed` → "Try again" after fixing the key → `Ready`) are unchecked.
- **`context/changes/article-paste-question-generation/reviews/impl-review.md`:**
  - F1 (`xmin` + timeout < lease), F2 (retry delay), F3 (`CancellationToken.None` on saves; untested) and F7 (error cleared on requeue): FIXED.
  - F6 (worker log storm when the DB is down): moved to F-01.
  - F10 (the manual steps above wait for the key): ACCEPTED.
- **`context/archive/2026-10-05-testing-account-barrier-abuse/research.md:48-49,142-148`:** automatic retries write no `GenerationRequest`; one counted request can buy up to `MaxAttempts` model calls. Supported (`GenerationProcessor.cs:159-180` writes no request).
- **`context/archive/2026-09-30-exclude-article-from-draw/plan.md:12,31`:** any write to a `Generating` article would make the worker drop its job and leave the article waiting for the lease, which is why exclusion is allowed only on `Ready`. Consistent with `TrySaveAsync`.
- **Inconsistency between documents (stated, not resolved here):** the key-dependent manual steps are listed differently in three places.
  - roadmap `:158`: 3.4–3.6.
  - test-plan §2 row #4: 3.5, 3.6, 4.8.
  - impl-review F10: all four.

## Related Research

- `context/archive/2026-10-05-testing-account-barrier-abuse/research.md` — daily limit, retry counting, advisory lock
- `context/archive/2026-10-05-testing-selection-signal-integrity/` — Phase 2 (pattern for host overrides via `WithWebHostBuilder` + `ConfigureTestServices`)

## Open Questions

1. **Seam for `OpenAiQuestionGenerator`.**
   - Add a transport or `ChatClient` injection point, so its status, timeout and output mapping (the table above) gets an HTTP-level test with a fake handler?
   - Or leave that mapping to manual steps 3.5 and 4.8?
   - The first changes production code for a test. The second leaves 9 rows of the mapping table unautomated.
2. **Fake generator shape.** Should `FakeQuestionGenerator` itself be extended with async outcomes (block until released, throw any exception, honour `ct`), or should a second, test-local generator be used for the race and cancellation tests? The existing tests rely on the synchronous per-title script.
3. **Observed behaviour to pin vs to change.** When a takeover fails an exhausted article while the original call is still running, the late success is discarded (inference from `GenerationProcessor.cs:65-69,142`). Pin it as accepted behaviour, or treat it as out of scope?
4. **Manual smoke timing.** Steps 3.5, 3.6 and 4.8 need a real OpenAI key, which the author does not have yet (CLAUDE.md, the `Sample` deviation). The phase can close its automated part now and leave the smoke as an explicit pending step, as S-02 F10 did.
