---
date: 2026-10-05T14:25:39+02:00
researcher: Claude (Opus 5.5) for konrad.kuznicki
git_commit: 0644611966cbbaf70d46431ed0c161bebb0c40a7
branch: main
repository: rewise (local, no remote)
topic: "Rollout Phase 6 — one Playwright smoke test of the minimal flow (risk #8)"
tags: [research, e2e, playwright, web, api, docker-compose, test-plan]
status: complete
last_updated: 2026-10-05
last_updated_by: Claude (Opus 5.5)
---

# Research: Smoke e2e of the minimal flow (risk #8)

**Date**: 2026-10-05T14:25:39+02:00
**Researcher**: Claude (Opus 5.5) for konrad.kuznicki
**Git Commit**: 0644611 (working tree: `context/foundation/test-plan.md` modified, uncommitted)
**Branch**: main
**Repository**: rewise (local)

## Research Question

From `context/foundation/test-plan.md` §2 risk #8 (line 66) and §3 Phase 6 (line 81): what must a single
Playwright (Chromium) test know to prove, in a real browser against the real API and database (generator
`Sample`), with no HTTP mocks, that a new user can register → paste an article → see `Ready` with a
question count → answer every post-add question → see a result where correct + incorrect = question count
with the post-add note → find the article in the library? Ground: how to start the stack locally and
whether Playwright `webServer` can do it; a unique account per run; waiting for `Ready` without fixed
sleeps; stable selectors; fit with the existing tooling and gates.

## Summary

- **Stack start.** Three processes are needed: Postgres (Compose service `postgres`, healthcheck present,
  `docker-compose.yml:16-22`), the API in Development on `http://localhost:5084` (`Properties/launchSettings.json:3-12`;
  `appsettings.Development.json:8-10` selects `Sample`), and `ng serve` on `:4200`, which is the **only**
  server that applies `web/proxy.conf.json` (`web/angular.json:57`, serve target). A build + static preview
  (the `/10x-e2e-setup` default) would drop the proxy and with it the very wiring risk #8 targets.
  The API and `ng serve` can both be Playwright `webServer` entries (`/health` for the API, `/` for the web);
  Postgres start and `dotnet ef database update` are not servers and must run before (global setup or a
  documented prerequisite) — `/health` returns 200 without touching the DB (`Program.cs:189`), so it does
  not prove the schema exists.
- **Database.** The API reads `ConnectionStrings:Rewise` (`Program.cs:46`), from user-secrets locally or from
  the env var `ConnectionStrings__Rewise` (Compose already uses that form, `docker-compose.yml:45`). Against
  the dev DB (`rewise`, `.env.example:4`) every run leaves one account + article + test behind; a separate
  `rewise_e2e` database on the same server is possible but does not exist yet. Decision for the plan.
- **Unique account.** Registration needs only a valid email and a password ≥ 12 chars, no composition rules,
  no confirmation (`Program.cs:125-148`; `web/src/app/register/register.ts:9`). The frontend logs in right
  after registering and navigates to `/` (`web/src/app/auth/auth.ts:78-89`, `register.ts:69`). A unique
  email per run (timestamp/random) gives a fresh account; the daily limit of 20 generations per account
  (`appsettings.json:5-10`) is not reachable with one article. No account-delete endpoint exists, so
  cleanup is not possible — the unique account is the isolation.
- **Waiting for `Ready`.** `Sample` waits 3 s (`Generation/SampleQuestionGenerator.cs:9,27`), the worker polls
  every 2 s when idle (`appsettings.json:22`), the article page polls every 2 s (`web/src/app/articles/articles.ts:67,152-154`).
  A web-first assertion on `data-status="Ready"` of `.article-status` (`web/src/app/article/article.html:8-26`)
  with a timeout (e.g. 30 s) waits without a fixed sleep. A failed attempt would add the 30 s retry delay
  (`appsettings.json:23-27`) — the timeout must be chosen with that in mind or a failure must surface fast via
  `data-status="Failed"`.
- **Selectors.** All UI strings are English, there is no `data-testid` in `web/src/app`; every input in the
  flow has a wrapping `<label>` (so `getByLabel` works) and every button has a text name. Pitfalls: several
  `role="status"` elements at once (header + page), option buttons change accessible name after answering,
  "Add article" appears as link, heading and button. Details below.
- **Oracle without `Sample`.** Read N from the UI (`.question-count` on the article page and/or "Question i of N"
  on the test page), count `data-correct="true|false"` on each server-scored feedback while answering, and
  assert the result line equals that tally and correct + incorrect = N. None of this uses `Sample`'s answer key.
- **Tooling fit.** Playwright is not installed (`web/package.json`), no browsers cached. E2e files outside
  `web/src` are not collected by Vitest (Angular unit-test builder globs from `src/`), not linted by `ng lint`
  (`web/angular.json:75-79`) and not type-checked by `tsconfig.app/spec.json`. But any new `web/` file switches
  on the full web branch of the commit gate (`.githooks/gates.mjs:58`), and the gate rejects untracked files in
  scope (`.githooks/pre-commit.mjs:45-55`) — Playwright output dirs must be gitignored before the first run is
  committed around. Test plan §5 (line 113) makes the smoke "recommended", not a gate.

## Detailed Findings

### 1. Local stack

- **Postgres** — service `postgres`, no profile, `postgres:18`, `127.0.0.1:${POSTGRES_PORT:-5432}`, named volume
  `rewise-pgdata` (`docker-compose.yml:5-15,57`); `POSTGRES_*` use `:?`, so Compose fails without `.env`
  (`:7-10`); healthcheck `pg_isready` every 5 s, 10 retries (`:16-22`), so `docker compose up -d --wait postgres`
  blocks until healthy (inference from the healthcheck; not run).
- **Compose `full` profile is unusable here** — the `api` service runs Production (`docker-compose.yml:39-54`),
  where `Sample` is rejected (`Program.cs:88-94`), so it needs a real OpenAI key (CLAUDE.md).
- **API** — `http` profile: `http://localhost:5084`, `ASPNETCORE_ENVIRONMENT=Development`
  (`Properties/launchSettings.json:3-12`). Missing/blank connection string → `InvalidOperationException` at
  startup (`Program.cs:46-52`). `UserSecretsId` in `rewise.csproj:7`. In Development with `Sample` no OpenAI key
  is bound (`Program.cs:86-109`). The worker runs only if `Generation:WorkerEnabled` (default true,
  `appsettings.json:21`; registration `Program.cs:112-115`) — integration tests turn it off
  (`tests/rewise.Tests/ApiFactory.cs:52`), the e2e needs it on. Development logs `Postgres: connected` after a
  5 s `CanConnectAsync`, without blocking or migrating (`Program.cs:154-174`).
- **Migrations** — no `Database.Migrate()` (CLAUDE.md hard rule). On an unmigrated DB the API starts and
  `/health` is 200, but registration fails. `dotnet ef database update` is needed first; no
  `IDesignTimeDbContextFactory` exists in the repo (grep over `*.cs`), so EF builds the app host and should read
  the same configuration sources, including `ConnectionStrings__Rewise` (inference, not run).
- **Frontend** — `npm start` = `ng serve` (`web/package.json` scripts); `proxyConfig` is on the serve target
  options, so it applies to every serve configuration (`web/angular.json:57`, default configuration
  `development` at `:67`); `/health` and `/api` → `http://localhost:5084` (`web/proxy.conf.json:1-10`).
  There is no preview script; `ng serve --configuration production` keeps the proxy (inference from
  `angular.json`; not run).
- **VS F5 interplay** — with `reuseExistingServer`, an API already running from Visual Studio on `:5084` would be
  reused (then the DB is whatever that API is configured with). A parallel `dotnet run` while VS holds `bin/`
  may fail to build (uncertain; not run).

### 2. Account and limits

- Identity (`Program.cs:125-148`): email as user name, unique; password ≥ 12, no composition rules; no
  confirmation; lockout 5 failures / 5 min.
- `POST /api/auth/register` → 200 empty body; failures are ValidationProblem incl. `DuplicateUserName`
  (`Api/AuthEndpoints.cs:38-61`); login is separate (`:63-77`) but the frontend chains it
  (`web/src/app/auth/auth.ts:78-89`). If the chained login fails the UI goes to `/login?registered=1`
  (`register.ts:72-74`).
- Tokens in `localStorage` key `rewise.auth` (`auth/auth.ts:13,151-163`); guards: anonymous → `/login`,
  logged-in on `/login|/register` → `/` (`auth/auth.guard.ts:7-18`).
- Article limits: content 500–60000 chars after trim, title ≤ 200, 20 generation requests / account / 24 h
  (`appsettings.json:5-10`; client mirror `web/src/app/articles/articles.ts:59-63`).

### 3. Flow, screen by screen (selectors and wait points)

| Step | Locator (recommended) | Anchor |
|---|---|---|
| Register | `getByLabel('Email')`, `getByLabel('Password')`, `getByRole('button', { name: 'Create account' })` | `web/src/app/register/register.html:4-32` |
| Logged in | `getByRole('button', { name: 'Log out' })`; heading "Your library", "Logged in as {email}" | `web/src/app/app.html:18-20`; `library/library.html:3-5` |
| To form | `getByRole('link', { name: 'Add article' })` | `library/library.html:22` |
| Form | `getByLabel('Title (optional)')`, `getByLabel('Article text')` (≥ 500 chars trimmed), `getByRole('button', { name: 'Add article' })` | `article-new/article-new.html:4-34`; `article-new.ts:15-20,54-60,80` |
| Detail | `waitForURL(/\/articles\/[0-9a-f-]+$/)`; `.article-status` `data-status` Queued → Generating → Ready (also Failed) | `article/article.html:8-26` |
| Ready | `.question-count` "{n} questions" / "1 question"; `getByRole('button', { name: 'Start test' })` | `article/article.html:39,55-64` |
| Test loop | `.progress` "Question {i} of {N}"; click `.options button.option` (first); wait `.feedback[data-correct]`; `getByRole('button', { name: 'Next' \| 'See result', exact: true })` | `test/test.html:10-42`; `test/test.ts:64-89` |
| Result | `.result` "{c} correct, {i} incorrect"; `.hint` contains "test right after adding the article"; link "Back to the article" | `test/test.html:44-57` |
| Library | row `ul.articles > li` filtered by title: badge `data-status="Ready"`, `.question-count`, `.last-test` contains "(post-add)" | `library/article-row.html:4-29`; `article-row.ts:7-12` |

Notes:
- **Several `role="status"` at once** — header `.api-status` (`app.html:4-16`) plus page status elements
  (`article.html:8`, `test.html:39,45`); a bare `getByRole('status')` violates strict mode. Scope by class.
- **Options are plain buttons, one click submits** (`test.ts:64-89`); after answering, "(correct answer)" /
  "(your answer)" is appended inside the buttons (`test.html:24-28`), changing accessible names — select by
  position, not name.
- **"Add article" × 3** (library link, h2, submit button) — use role.
- **Library is not polled** — loaded once; after the test it shows the final row state on navigation.
- **Article page after the post-add test** shows "Post-add test: {c} correct, {i} incorrect" and
  "Completed tests: 1" but not "Last test" (that one excludes post-add) (`article.html:40-54`) — a second,
  independent place to cross-check the result, if wanted.
- Line-wrapped text in templates (`.hint`, `.last-test`) — use `toContainText`/regex, not exact match.
- Existing stable hooks: `data-status`, `data-correct`, `data-state`, classes `.question-count`, `.progress`,
  `.feedback`, `.result`, `.post-add-result`, `.last-test`.

### 4. Oracle (what must not come from `Sample`)

- `Sample` always returns the same 5 questions with a known correct index
  (`Generation/SampleQuestionGenerator.cs:13-21`); `QuestionSetValidator` shuffles. Using "5" or the known key
  would be an implementation oracle (test-plan §2 #8 anti-pattern).
- Implementation-independent checks available in the UI: N from `.question-count` equals N from
  "Question 1 of N"; the number of answered questions equals N; tally of `data-correct` feedback equals the
  `.result` counts; correct + incorrect = N; post-add note visible; library row shows the same N and "(post-add)".

### 5. Tooling and gates

- **Skills.** `/10x-e2e-setup` installs `@playwright/test`, writes `playwright.config.ts` (`testDir: ./tests/e2e`,
  `webServer` on build + preview, `setup` project with `storageState`, trace/screenshot on failure), a seed test,
  `playwright-cli` wiring and the `## E2E` section of `context/foundation/test-stack.md` (file does not exist yet)
  (`.claude/skills/10x-e2e-setup/SKILL.md:11-30,80-95`). `/10x-e2e` requires that infrastructure and redirects
  otherwise (`.claude/skills/10x-e2e/SKILL.md:40,96-109`). Order: setup → plan → `/10x-e2e testing-e2e-smoke`.
- **Conflicts with this repo** (each a planning decision):
  1. build + preview loses the proxy → use `ng serve` (the template allows the dev command when no preview
     script exists, `references/playwright-setup-templates.md:61-63`).
  2. API and Postgres are outside the skill's single app `webServer` (`SKILL.md:22`) → add an API `webServer`
     entry and a pre-step for Compose + migrations, or document them as prerequisites.
  3. `storageState` login vs. registering inside the flow — risk #8 *is* the signed-out path; `auth: none`
     (`playwright-setup-templates.md:68-69`) or the test opts out with an empty storage state
     (`references/seed-test-pattern.md:83-90`).
  4. The seed test would be the smoke test itself (test plan wants exactly one, `test-plan.md:95`).
  5. Cleanup rule (`references/e2e-quality-rules.md:23-26`) cannot be met — no account deletion; justified
     exception: unique account per run.
- **Gates.** Any `web/` non-`.md` path is in the web branch (`.githooks/gates.mjs:58`): pre-commit runs lint,
  two `ngc` checks, Vitest and build (`.githooks/pre-commit.mjs:89-100`) and rejects untracked in-scope files
  (`:45-55`). `test-results/`, `playwright-report/`, `playwright/.auth/`, `.playwright-cli/` are not ignored today
  (neither `.gitignore` nor `web/.gitignore`). Stop hook also picks up untracked web files
  (`.claude/hooks/end-of-turn.mjs:38`). PostToolUse lint only covers `web/src/**`
  (`.claude/hooks/lint-edited-file.mjs:24`).
- **Not collected / not checked.** Vitest via `@angular/build:unit-test` (`web/angular.json:69-74`) discovers
  `**/*.spec.ts` with `cwd` = source root `src/` (from the builder source in `node_modules`), so `web/e2e` or
  `web/tests/e2e` is not run by Vitest. `ng lint` patterns are `src/**` (`web/angular.json:75-79`);
  `tsconfig.app.json` / `tsconfig.spec.json` include only `src/**`. So no existing gate lints or type-checks e2e
  files; `@types/node` is not installed.
- **Install state.** No `web/node_modules/@playwright`, no `%LOCALAPPDATA%\ms-playwright`, Node 22.12.0 /
  npm 10.9.0. `npm i -D` adds to the existing lock (the npm 10.9.0 crash in CLAUDE.md is on a fresh resolve).
  Whether the Chromium download passes the company network is unverified.

## Code References

- `docker-compose.yml:5-22,39-54` — postgres service + healthcheck; `full` profile API (Production)
- `Properties/launchSettings.json:3-12` — `http` profile, port 5084, Development
- `Program.cs:46-52` — required connection string; `:86-115` — generator choice, `Sample` guard, worker toggle; `:125-148` — Identity options; `:189` — `/health`
- `appsettings.json:5-27`, `appsettings.Development.json:8-10` — limits, generation timings, `Sample`
- `Generation/SampleQuestionGenerator.cs:9,13-27` — 3 s delay, 5 fixed questions
- `Api/AuthEndpoints.cs:38-77` — register / login
- `web/proxy.conf.json:1-10`, `web/angular.json:57,67,69-79` — proxy, serve, unit-test, lint
- `web/src/app/auth/auth.ts:78-89,151-163` — register-then-login, token storage
- `web/src/app/articles/articles.ts:59-67,143-155` — limits, poll interval and stop conditions
- `web/src/app/article/article.html:8-64`, `web/src/app/test/test.html:10-57`, `web/src/app/library/article-row.html:4-48`
- `.githooks/gates.mjs:58-60`, `.githooks/pre-commit.mjs:45-55,89-100`, `.claude/hooks/end-of-turn.mjs:38-64`

## Architecture Insights

- Risk #8 is about the joints that every cheaper layer mocks: proxy (`ng serve`), `authInterceptor` + guard,
  polling to a terminal state, worker pick-up. Any setup that bypasses one of them (static preview, API
  `storageState` login, `Generation:WorkerEnabled=false`) weakens the test to a duplicate of existing layers.
- The tenancy barrier makes a unique account a sufficient data isolation for the assertions: the new account
  sees only its own article, so leftover rows from earlier runs cannot satisfy or break the checks.
- State matrices stay in `library.matrix.spec.ts` / contract specs (test-plan §6.1–6.2); the e2e asserts only
  the happy-path outcome.

## Historical Context (from prior changes)

- E2e/Playwright was explicitly out of scope in `context/archive/2026-09-29-frontend-shell/plan.md:38`,
  `context/archive/2026-10-01-main-page-ui/plan.md:74`, `context/archive/2026-10-05-testing-selection-signal-integrity/plan.md:58`,
  `context/changes/testing-generation-failure-paths/plan.md:63` — supported: no browser test exists today.
- Manual smokes with a real OpenAI key (failure paths) in `context/changes/testing-generation-failure-paths/plan.md:353-379`
  — different scope (real key, failures); no overlap with a `Sample` happy path.
- "End-to-end" in `context/changes/article-paste-question-generation/plan.md:214,317` and others means API-level
  integration, not a browser.
- `roadmap.md` has no mention of e2e.

## Related Research

- Not applicable — no prior e2e research.

## Open Questions (for `/10x-plan`)

1. **Who starts what.** API as a second `webServer` entry (`dotnet run --project rewise.csproj --launch-profile http`,
   url `http://localhost:5084/health`) vs. a documented manual prerequisite (VS F5); Compose + `dotnet ef database update`
   in `globalSetup` vs. prerequisite. `reuseExistingServer` makes both work locally.
2. **Which database.** Dev DB (`rewise`, accepted pollution: one account per run) vs. a dedicated `rewise_e2e`
   passed through `ConnectionStrings__Rewise` in `webServer.env` and migrated before the run.
3. **Location and wiring.** `web/tests/e2e` (skill default) or `web/e2e`; `npm run e2e` script; no gate (test plan §5
   "recommended") — or a manual step in the definition of done for flow-touching changes.
4. **Auth setup project.** Drop it (`auth: none`) — recommended by the risk itself — vs. keep it for future tests.
5. **Type-checking e2e files.** None of the existing gates covers them; accept, or add a `tsconfig.e2e.json` + `@types/node`.
6. **Network.** Chromium download through the company network — verify at setup.
7. **Proof of effectiveness.** Which deliberate break proves the smoke catches a joint (e.g. wrong proxy target,
   interceptor not attaching the token, polling not stopping at `Ready`) — to be chosen in the plan, as earlier phases did.
