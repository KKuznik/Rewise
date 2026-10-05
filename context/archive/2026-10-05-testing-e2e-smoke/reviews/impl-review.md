<!-- IMPL-REVIEW-REPORT -->
# Implementation Review: Smoke e2e minimalnego przepływu

- **Plan**: context/changes/testing-e2e-smoke/plan.md
- **Scope**: Full plan
- **Reviewed phases**: 1, 2, 3, 4
- **Date**: 2026-10-05
- **Verdict**: NEEDS ATTENTION
- **Findings**: 0 critical, 3 warnings, 4 observations

## Verdicts

| Dimension | Verdict |
|-----------|---------|
| Plan Adherence | PASS |
| Scope Discipline | PASS |
| Safety & Quality | WARNING |
| Architecture | PASS |
| Pattern Consistency | WARNING |
| Success Criteria | WARNING |

Evidence: `git diff 1756fd2^..HEAD -- web/src` empty (breaks reverted); automated criteria 2.3, 3.3, 4.1 pass; `E2E_PORT=4210 npm run e2e` green from cold (22.0 s), clean tree after. Approved deviations (installed Chrome, preparation in the npm script, brand guard) are documented in test-stack.md, test-plan §6.6/§6.7 and CLAUDE.md. Root `.gitignore` `.playwright-cli/` line (from `playwright-cli install`) is an unplanned but benign extra.

## Findings

### F1 — The `Sample` generator is assumed, not enforced

- **Severity**: ⚠️ WARNING
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Safety & Quality
- **Location**: web/playwright.config.ts:41-49
- **Detail**: The API webServer entry relies on `appsettings.Development.json:9` (`Generator: Sample`). CLAUDE.md tells the author to switch that to `OpenAI` once the key arrives. From then on every `npm run e2e` would call the paid model, the generation would exceed the test's 30 s `Ready` wait (`OpenAI:TimeoutSeconds` 120), and the docs ("Development, `Sample`") would be wrong. A reused VS F5 API can run with OpenAI too.
- **Fix**: Add `env: { Generation__Generator: 'Sample' }` to the API webServer entry (env vars override appsettings; `Program.cs` allows `Sample` in Development, which the `http` profile sets), and note in test-stack.md / CLAUDE.md that a reused F5 API must run with `Sample`.
  - Strength: Keeps the e2e free and deterministic regardless of the author's local generator choice.
  - Tradeoff: A reused F5 API is still outside the config's control — only documented.
  - Confidence: HIGH — standard ASP.NET Core env override (`__` separator), as Compose already does for `ConnectionStrings__Rewise`.
  - Blind spot: Not verified with a run whose appsettings say `OpenAI`.
- **Decision**: FIXED — env `Generation__Generator: Sample` on the API webServer entry; test-stack.md and CLAUDE.md note that a reused F5 API must run with Sample; smoke green (22.1 s)

### F2 — Installed playwright-cli skill contradicts the local-only phase

- **Severity**: ⚠️ WARNING
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Pattern Consistency
- **Location**: .claude/skills/playwright-cli/SKILL.md:402-411, 467-476
- **Detail**: The third-party skill (loaded into agent context) instructs `gh pr create/comment --attach` (uploads to GitHub — forbidden in the local-only phase), `npm install -g @playwright/cli@latest` (test-stack.md: no global install) and `npx playwright cli` (test-stack.md: `npx -y @playwright/cli`).
- **Fix A ⭐ Recommended**: One line in CLAUDE.md (Commands, E2E smoke bullet): the playwright-cli skill's PR-attachment and global-install guidance does not apply; use `npx -y @playwright/cli -s=rewise`.
  - Strength: Survives a re-install of the skill (which overwrites SKILL.md); CLAUDE.md is the project's rule source.
  - Tradeoff: The conflicting text stays in the skill; relies on the agent weighting CLAUDE.md.
  - Confidence: HIGH — CLAUDE.md is always loaded and overrides defaults.
  - Blind spot: None significant.
- **Fix B**: Edit SKILL.md — remove the PR-attachments section and the global-install line.
  - Strength: The agent never sees the conflicting instruction.
  - Tradeoff: `playwright-cli install --skills=claude` overwrites the edit silently.
  - Confidence: MED — durable only until the next re-install.
  - Blind spot: Other references/*.md may carry similar guidance (`references/pr-attachments.md`).
- **Decision**: FIXED (Fix A) — CLAUDE.md E2E smoke bullet: `npx -y @playwright/cli -s=rewise`; the skill's global install and `gh` PR attachments do not apply

### F3 — Test plan §6.6/§6.7 out of date after the epilogue

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Success Criteria
- **Location**: context/foundation/test-plan.md:379 (§6.7), §6.6 "Asercja"
- **Detail**: §6.7 still says "Ręczne sprawdzenia planu jeszcze otwarte: 1.2, 1.5, 1.6, 2.4, 2.5, 3.4", but the epilogue 8c44d5a marked them confirmed. §6.6 says the test asserts „Logged in as <e-mail>”; the code asserts only the e-mail text (`smoke.spec.ts:49`, the `<strong>` from `/api/me`).
- **Fix**: Replace the §6.7 sentence with "ręczne sprawdzenia potwierdzone przez autora (8c44d5a)" and reword §6.6 to "e-mail zalogowanego (z `/api/me`)".
- **Decision**: FIXED — §6.7 notes the manual checks confirmed (8c44d5a) and the Sample pin from F1; §6.6 names the e-mail from `/api/me` (heading and Log out show without the token)

### F4 — E2E files are in the web gate's scope but checked by none of its tools

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: web/angular.json:75-79 (lintFilePatterns), .githooks/gates.mjs:58
- **Detail**: Staging only `web/tests/e2e/*.ts` or `web/playwright.config.ts` runs the full web gate, but `ng lint`, `ngc` and Vitest cover only `src/**`, so the staged bytes are not checked. Type-checking was deliberately out of scope (plan, "What We're NOT Doing"); lint was not discussed — a manual `npx eslint` on the files passes today.
- **Fix**: Add `tests/**/*.ts` and `playwright.config.ts` to `lintFilePatterns` (lint only; typecheck stays out of scope).
- **Decision**: FIXED — `web/angular.json` lintFilePatterns add `tests/**/*.ts` and `playwright.config.ts`; `npm run lint` green; typecheck stays out of scope

### F5 — `prepare.mjs` trusts any 200 on :5084

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: web/tests/e2e/prepare.mjs:27-36, 49-54
- **Detail**: `apiIsRunning` checks only `response.ok`. A foreign app answering 200 on `/health` selects `--no-build`; if `bin/` was never built the failure hint ("Is ConnectionStrings:Rewise set…") misleads. Not destructive, and the test's "API ok" guard still fails loudly.
- **Fix**: Require `(await response.json()).status === 'ok'` and give the `--no-build` run its own hint ("was the API on :5084 built from this checkout?").
- **Decision**: FIXED — `apiIsRunning` requires `{ status: "ok" }`; the `--no-build` run has its own hint; both branches checked (cold run green 24.3 s; with an API on :5084 → `--no-build`)

### F6 — Seven manual checks confirmed in one message, three without evidence in the repo

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Success Criteria
- **Location**: context/changes/testing-e2e-smoke/plan.md (Progress 1.2, 1.6, 2.5)
- **Detail**: The epilogue flipped 1.2, 1.5, 1.6, 2.4, 2.5, 3.4 and 4.2 on one confirmation ("jest git"). 1.5, 2.4, 3.4 and 4.2 are reviews of committed artifacts; 1.2 (VS F5 reuse), 1.6 (Docker off) and 2.5 (trace) leave no trace in the diff or this session, so they rest on the author's word.
- **Fix**: None needed if they were run; otherwise run them once (the commands are in the plan) — the cheapest is 1.6 (stop Docker, `npm run e2e`).
- **Decision**: ACCEPTED — the author confirms 1.2, 1.6 and 2.5 were run; rows stay [x]

### F7 — playwright-cli output outside ignored paths; CLI version unpinned

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: .gitignore, context/foundation/test-stack.md:18
- **Detail**: `playwright-cli state-save` / `screenshot` write to the cwd (outside `.playwright-cli/`); state files carry bearer tokens from localStorage. At the repo root they are neither ignored nor blocked by the commit gate. test-stack.md records `@playwright/cli` 0.1.22, but `npx -y @playwright/cli` always pulls the latest.
- **Fix**: Note in test-stack.md to save state/screenshots under `.playwright-cli/` and pin `npx -y @playwright/cli@0.1.22`.
- **Decision**: FIXED — `npx -y @playwright/cli@0.1.22` pinned in CLAUDE.md, test-stack.md and test-plan (§4, §6.6); state-save files and screenshots only under `web/.playwright-cli/` (test-stack.md, CLAUDE.md)
