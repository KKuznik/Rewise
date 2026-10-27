<!-- IMPL-REVIEW-REPORT -->
# Implementation Review: AI code review w GitHub Actions

- **Plan**: context/changes/ci-cd-code-review/plan.md
- **Scope**: Full plan
- **Reviewed phases**: 1, 2, 3
- **Date**: 2026-10-27
- **Verdict**: NEEDS ATTENTION
- **Findings**: 0 critical, 5 warnings, 5 observations

## Verdicts

| Dimension | Verdict |
|-----------|---------|
| Plan Adherence | PASS |
| Scope Discipline | WARNING |
| Safety & Quality | WARNING |
| Architecture | PASS |
| Pattern Consistency | WARNING |
| Success Criteria | PASS |

Notes: every planned item is implemented; the deviations (build.mjs + createRequire banner, `generateText` + `Output.object`, `createOpenAI` + key redaction, head of an oversized first file, fail-closed also removing `ai-cr:review`, package-local `.gitattributes`, Stop hook without the `dist/`-vs-index step, extra test-plan rows) were reported during implementation and are benign. Automated criteria re-run 2026-10-27: typecheck PASS, 22 tests PASS, `npm run check` PASS, no-key exit 1 without the secret, `{{CR_CRITERIA}}` count 0, actionlint 1.7.7 exit 0. Manual rows 1.6, 2.4, 2.5, 3.4 were confirmed by the author in the session.

## Findings

### F1 — The PR under review supplies the reviewer that judges it

- **Severity**: ⚠️ WARNING
- **Impact**: 🔬 HIGH — architectural stakes; think carefully before deciding
- **Dimension**: Safety & Quality
- **Location**: .github/workflows/ai-review.yml:45 (`uses: ./.github/actions/ai-reviewer`)
- **Detail**: The local action is checked out from the PR merge commit. A same-repo PR can change `dist/review.js` or `action.yml` to print `{"verdict":"pass"}`, and that code runs with `AI_REVIEW_OPENAI_API_KEY` and a token with `pull-requests`/`issues: write`. Fork PRs get no secret, so only someone with push rights can do it. Nothing in CI checks `dist/` against `src/` (only the local hook does). The plan did not consider this.
- **Fix A ⭐ Recommended**: Run the action from the base branch — a second `actions/checkout` with `ref: ${{ github.base_ref }}` into `path: _reviewer`, then `uses: ./_reviewer/.github/actions/ai-reviewer`.
  - Strength: A PR can no longer change the code that grades it; changes to the reviewer take effect only after merge.
  - Tradeoff: A PR that improves the reviewer is judged by the old one; one more checkout step.
  - Confidence: HIGH — standard pattern for trusted tooling in `pull_request` workflows.
  - Blind spot: Not runnable locally; verify on the first GitHub PR.
- **Fix B**: Keep it, record the risk, add CODEOWNERS on `.github/` once the repo has collaborators.
  - Strength: Zero change now; the repo is solo.
  - Tradeoff: The gate stays bypassable by anyone with push rights.
  - Confidence: MED — fine while solo, wrong once others push.
  - Blind spot: Course reuse of this workflow in a team repo.
- **Decision**: FIXED via Fix A — reviewer checked out from the base branch (_reviewer, persist-credentials: false). Limit: on pull_request the workflow YAML itself comes from the PR, so a pusher can still edit ai-review.yml; full protection needs human review of .github/ (CODEOWNERS + branch protection) once collaborators exist.

### F2 — Workflow header recommends a required check that a skipped job can turn green

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Scope Discipline
- **Location**: .github/workflows/ai-review.yml:8, :23
- **Detail**: The plan deliberately left the check non-required ("What We're NOT Doing": skipped job on an unrelated label reads as passing until verified on GitHub). The workflow header still says "Make the `review` check required in branch protection to turn the verdict into a merge gate." Following it opens the bypass: add any label after `fail` → skipped `review` check (uncertain GitHub resolution, but likely).
- **Fix**: Replace the header line with the plan's position: labels `ai-cr:*` are the signal; do not make `review` required until the skipped-on-label behaviour is verified on GitHub (or a cheap no-model path replaces the skip).
- **Decision**: FIXED — header now says labels are the signal and review must not be required until the skip behaviour is verified on GitHub.

### F3 — No timeouts on the job or the model call

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: .github/workflows/ai-review.yml:22 (job), .github/actions/ai-reviewer/src/review.ts:27
- **Detail**: No `timeout-minutes` (default 360 min) and no `abortSignal` on `generateText`; a hung OpenAI connection holds the runner and the concurrency slot for hours.
- **Fix**: `timeout-minutes: 10` on the job and `abortSignal: AbortSignal.timeout(120_000)` in `runReview` (rebuild `dist/`).
- **Decision**: FIXED — timeout-minutes: 10 on the job, abortSignal: AbortSignal.timeout(120_000) in runReview; dist rebuilt.

### F4 — Retry label `ai-cr:review` is never created

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: .github/workflows/ai-review.yml:94-95
- **Detail**: The workflow creates `ai-cr:passed` and `ai-cr:failed`, but the retry label from the requirements has to be created by hand before the documented retry works.
- **Fix**: Add `gh label create ai-cr:review --color <colour> --force` next to the other two.
- **Decision**: FIXED — gh label create ai-cr:review --color 1D76DB --force.

### F5 — Stop hook budget exceeded when web and reviewer change in one turn

- **Severity**: ⚠️ WARNING
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Pattern Consistency
- **Location**: .claude/hooks/end-of-turn.mjs:109, .claude/settings.json:14
- **Detail**: The harness kills the Stop hook after 180 s. The web branch can already take 135 s and .NET 210 s (pre-existing); the reviewer branch adds up to 60 s, so a turn touching web + reviewer can be killed and check nothing. Also: every such turn rebuilds the committed `dist/` in the working tree.
- **Fix**: Run the reviewer branch only when no other branch ran in the same turn (note otherwise: "reviewer checks deferred to the commit gate").
  - Strength: Keeps the hook inside its budget without touching the harness timeout.
  - Tradeoff: Mixed turns check the reviewer only at commit time.
  - Confidence: MED — budget figures read from the code, not measured.
  - Blind spot: The .NET branch alone already exceeds 180 s in the worst case (pre-existing).
- **Decision**: FIXED — reviewer branch of the Stop hook runs only when no web/.NET branch ran; otherwise a note defers it to the commit gate.

### F6 — `gh api` failure creates a duplicate comment

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: .github/workflows/ai-review.yml:86-87
- **Detail**: Steps run as `bash -e` without `pipefail`; if the comment listing fails, `head` succeeds, `comment_id` is empty and a second marker comment is POSTed.
- **Fix**: Use `--jq '[...] | first // empty'` without `head` (or `set -o pipefail`).
- **Decision**: FIXED — listing captured without a pipe (bash -e fails the step), first id via parameter expansion.

### F7 — A review without a verdict leaves the previous comment saying "pass"

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: .github/workflows/ai-review.yml:100-106
- **Detail**: Fail-closed drops the label and fails the check, but the earlier `<!-- ai-cr -->` comment keeps its old verdict.
- **Fix**: In the no-verdict step, upsert the comment with "review nie zakończył się — sprawdź logi" (reuse the upsert logic).
- **Decision**: FIXED — Drop stale pass label runs first; Comment step (if: !cancelled()) upserts a "brak werdyktu" comment with the run link; Label step separate.

### F8 — Non-ASCII paths appear quoted in the omitted-files note

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: .github/workflows/ai-review.yml:42, .github/actions/ai-reviewer/src/input.ts:41-45
- **Detail**: With default `core.quotepath`, git prints `"a/za\305\274..."`, the header regex fails and the note shows the raw header.
- **Fix**: `git -c core.quotepath=false diff ...` in the workflow.
- **Decision**: FIXED — git -c core.quotepath=false diff.

### F9 — Model output is not bounded

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: .github/actions/ai-reviewer/src/review-schema.ts:17-62
- **Detail**: Scores carry 1–10 only in descriptions (comment can show `0/10`, `11/10`); `summary` goes to the PR comment as is (could carry @mentions/links from an injected diff).
- **Fix**: Clamp scores to 1–10 in `runReview` and accept the summary as is (human reads it).
- **Decision**: FIXED — scores clamped to 1–10 (rounded) in runReview, test added; summary left as is.

### F10 — Redaction is untested; one "no key in message" assertion is vacuous

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Success Criteria
- **Location**: .github/actions/ai-reviewer/src/main.ts:8-9, src/input.test.ts (missing-key case)
- **Detail**: `redact` (key and `sk-…` scrubbing) has no test; the missing-key case sets the key to `""`, so its "key not in message" check cannot fail.
- **Fix**: Export `redact` to its own module and test it with a fake `sk-proj-…` key; drop the vacuous assertion.
- **Decision**: FIXED — redact moved to src/redact.ts with tests (fake sk-proj- key); vacuous assertion split into its own test without it.
