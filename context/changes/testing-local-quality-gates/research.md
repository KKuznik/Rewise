---
date: 2026-10-05T13:08:11+02:00
researcher: Claude (Opus 5.5) for konrad.kuznicki
git_commit: f4a2f83
branch: main
repository: rewise (local, no remote)
topic: "Ground rollout Phase 5 of test-plan.md — local quality gates (hook po edycji + pre-commit)"
tags: [research, testing, quality-gates, claude-code-hooks, pre-commit, contract, barrier, post-add]
status: complete
last_updated: 2026-10-05
last_updated_by: Claude (Opus 5.5)
---

# Research: Bramki jakości lokalnie (test-plan Phase 5)

**Date**: 2026-10-05T13:08:11+02:00
**Researcher**: Claude (Opus 5.5) for konrad.kuznicki
**Git Commit**: f4a2f83 (working tree: uncommitted `context/foundation/test-plan.md`, untracked `.claude/prompts/m3l2-ad-hoc-testing.md` and this change folder)
**Branch**: main
**Repository**: rewise (local only)

## Research Question

Ground rollout Phase 5 of `context/foundation/test-plan.md` (§3 row 5, §5 Quality Gates): gates that block a regression
at edit time and before commit — an edit that breaks build/lint/nullability, the contract test (#1), the barrier (#5) or
the post-add flag (#2) must signal the agent in its loop before the change reaches a commit; the §5 gates (build + lint,
`dotnet test rewise.sln`, `npm test -- --watch=false`, contract) must actually fail on a deliberately broken file.
Constraints: local phase (no CI, no push); `dotnet test` needs Docker; pick the gate per moment (cost × signal);
`UPDATE_CONTRACT_FIXTURES` never set in a hook.

## Summary

1. **Half of this phase already exists and the test plan does not know it.** Commit `6099282` (2026-10-03,
   "chore(hooks): agent quality gates as Claude Code hooks") added a PostToolUse ESLint hook and a Stop hook
   (`.claude/settings.json:1-19`, `.claude/hooks/lint-edited-file.mjs`, `.claude/hooks/end-of-turn.mjs`). It was made
   without a change folder; the commit message says it was proven on 24 cases. `test-plan.md:96` still says
   "hooki agenta | none yet — see Phase 5", and §4 counts 17 Vitest specs, while the current run has 20 files / 253 tests.
2. **The pre-commit half does not exist.** `.git/hooks` holds only `*.sample` files, `core.hooksPath` is unset, there is
   no husky and no `.github/`. Yet `end-of-turn.mjs:5` and `:86` hand work to "the commit gate", so two gaps of the Stop
   hook currently have nowhere to land.
3. **The Stop hook goes silent in three inspected situations**, and in each one the backend guards for #1 (backend side),
   #2, #5 and #6 do not run:
   - Docker is down: `dotnet test` is skipped without a message (`end-of-turn.mjs:85`).
   - The agent committed during the turn: `git diff HEAD` plus untracked files is empty, so the hook exits 0
     (`end-of-turn.mjs:40-48`). `/10x-implement` commits once per phase inside the turn
     (`.claude/skills/10x-implement/SKILL.md:295-307`), so this is the normal flow, not an edge case.
   - It is the second stop in a row: `stop_hook_active` lets the agent finish (`end-of-turn.mjs:17`). This is by design.
4. **Cost is low enough for a full gate at commit.** Measured on this machine (warm, Docker up, 2026-10-05):

   | Command | Time |
   |---|---|
   | `dotnet build rewise.sln` | 6 s (1 s no-op) |
   | `dotnet test rewise.sln --no-build` | 19 s (252 passed) |
   | `ngc` app + spec | 5 s + 3 s |
   | `eslint src` | 8 s |
   | `ng test --watch=false` | 15 s (253 passed) |
   | `ng build` | 5 s |

   The whole set takes about 61 s, sequentially and warm. A cold build is not measured. That fits a pre-commit hook. The
   Stop hook's sum of internal timeouts (worst case 30+45+45+60 for web plus 90+15+120 for .NET = 405 s) exceeds its
   180 s `timeout` in `settings.json:14`. That only bites when the tools hang, not at measured speeds.
5. **Recommended shape** (the plan decides): a committed `.githooks/pre-commit` (sh → `node .githooks/pre-commit.mjs`) with
   `.githooks/* text eol=lf`, enabled once by hand with `git config core.hooksPath .githooks`. This is the only option
   that also covers the author's commits from VS 2022 and the terminal.

   At commit time the hook runs the full §5 set for the staged scope: build + `dotnet test` (block, not skip, when Docker
   is down), the web typecheck/lint/test/build, and the removal of `UPDATE_CONTRACT_FIXTURES`. A hand-edited contract
   fixture must also run `dotnet test`.

   The Stop hook needs smaller fixes: run the Docker-free test classes when Docker is down, and route
   `web/src/testing/contract/*.json` to the .NET branch too.
6. **Every break-check named in the phase intent can be done by mutation.** Each one has an existing test that fails on
   the mutation (anchors under "Break-check candidates"). The research did not run the mutations through the hooks; that
   is the plan's verification step.

## Detailed Findings

### Existing agent hooks (commit 6099282)

- `.claude/settings.json:3-11`: PostToolUse `Write|Edit` → `lint-edited-file.mjs` (30 s). `:12-18`: Stop →
  `end-of-turn.mjs` (180 s).
- `lint-edited-file.mjs:24`: acts only on `web/src/**/*.{ts,html}`, the same scope as `ng lint`'s `lintFilePatterns`.
  `:27-30`: `npx eslint --quiet <file>`, and on errors exit 2 with stderr. It does not touch `.cs` files; the per-edit
  .NET signal is left to the Stop hook (a build per edit is not attempted).
- `end-of-turn.mjs`:
  - `:17` gives one retry via `stop_hook_active`/`loop_count`.
  - `:22-23` deletes `UPDATE_CONTRACT_FIXTURES` from the child environment. The intent's constraint is already met
    for this hook.
  - `:40-47` takes the changed set from `git diff --name-only HEAD` plus `git ls-files -o --exclude-standard`.
  - `:50-56` defines the branches. Web is `web/**` minus `.md`. .NET is `.cs|.csproj|.sln|.props|.targets|appsettings*.json`
    outside `web/`.
  - `:60-71` is the web branch: ESLint on changed `web/src` files, `ngc -p tsconfig.app.json` and `tsconfig.spec.json`
    with `--noEmit`, and the whole `ng test`.
  - `:73-107` is the .NET branch. `dotnet build` blocks on any `: error|warning XX123` line (baseline 0 warnings) except
    MSB3021/3026/3027, the lock from VS F5. `dotnet test --no-build` runs only if `docker info` succeeds (`:85`). Failed
    blocks are parsed from the English console logger (`DOTNET_CLI_UI_LANGUAGE=en` at `:21`; verified: with it the
    summary prints `Passed!`, without it Polish).
- Signal protocol: only exit 2 plus stderr reaches Claude (`.claude/skills/10x-configure-hook/references/anthropic.md:56-60`).
  A Stop hook can block at most 8 times in a row (`:64`). Timeouts are in seconds (`:68`).

### Coverage against the phase intent

| Case | Per-edit | Stop hook | Anchor |
|---|---|---|---|
| Build/nullability error in `.cs` | — | yes: build blocks on errors and warnings | `end-of-turn.mjs:74-84`; `Nullable=enable` in both csproj, no `TreatWarningsAsErrors` |
| Lint error in an edited `web/src` file | yes | yes | `lint-edited-file.mjs:27`, `end-of-turn.mjs:61-64` |
| Type error in a template/spec | — | yes (ngc app + spec) | `end-of-turn.mjs:65-68` |
| #1 DTO change in `Api/*.cs` | — | yes **only with Docker** (`ContractFixtureTests`, 5 tests) | `:85` |
| #1 fixture JSON hand-edited, keys no longer match the TS type | — | yes (`contract.ts` guard in Vitest) | `web/src/testing/contract.ts` |
| #1 fixture JSON hand-edited, still type-valid but no longer what the API returns | — | **no**: only the web branch fires, `ContractFixtureTests` does not run | `:54-56` |
| #2 `SessionPool` filter / flag write (`SelectionSignalIntegrityTests` 3, `SessionPoolTests` 8) | — | Docker only | `:85` |
| #5 unmarked `IgnoreQueryFilters`/raw SQL (`BarrierGuardTests`, a pure file scan, 1 test, 218 ms) | — | Docker only, although it needs no container | `:85`; `BarrierGuardTests.cs:51-58` |
| #5 new route without a registry entry (`ApiRouteRegistryTests` 6) | — | Docker only | |
| #6 key exposure (`AnswerKeyExposureTests` 2) | — | Docker only | |
| Anything, after the agent committed within the turn | — | **no** (empty diff → exit 0) | `:40-48` |
| Anything, on the second stop in a row | — | no (by design) | `:17` |
| Author's commit from VS / terminal | — | no (agent hooks only) | |

Files outside both branches, so no gate fires:
- `docker-compose.yml`: its `postgres:18` tag must match `tests/rewise.Tests/ApiFactory.cs:24` and `PostgresFixture.cs:11`,
  and only comments tie them together.
- `Dockerfile`, `.dockerignore`, `.config/dotnet-tools.json`, `Properties/launchSettings.json`, `.env.example`, `rewise.http`.

Files that fire the web branch but are only partly checked:
- `web/eslint.config.js`: ESLint runs only on changed `web/src` files.
- `web/angular.json` budgets: only `ng build` checks them. By the coverage worker's reading, component styles warn at 4 kB
  and error at 8 kB.
- `web/package.json` and `package-lock.json`: no install, so checks run against the old `node_modules`.

`BarrierGuardTests.cs:54` skips path segments `bin, obj, tests, web, Migrations, .git, context, .claude`
(case-insensitive). Raw SQL in migrations is deliberately exempt (`:51`). Not a gate gap; noted for the plan.

`ngc --noEmit` vs `npm run build` / `npm run lint`: `ng build` (production config) adds budgets, style/asset bundling and
optimization. `ng lint` covers all of `src/**`, while the hook lints only changed files with `--quiet`. `tsconfig.app.json`
excludes `src/testing/**`, so `contract.ts` is type-checked only through specs. Source for this paragraph: the coverage
worker's reading of `web/angular.json` and `web/tsconfig*.json`; the anchors were not re-read by the primary.

### Pre-commit mechanism options

- **(a) `.githooks/` + `core.hooksPath`**: recommended.
  - Covers commits from the CLI, from the agent's Bash, and (expected, unverified) from VS 2022, which runs hooks through
    its bundled Git for Windows `sh`.
  - Line endings are a real risk. `core.autocrlf=true` is set system-wide (`C:/Program Files/Git/etc/gitconfig`, per the
    pre-commit worker), and `.gitattributes:2` pins only `web/src/testing/contract/*.json`. A CRLF sh hook fails
    (`/bin/sh^M`), so add `.githooks/* text eol=lf`.
  - `node` is at `/c/Program Files/nodejs/node` (22.12.0). Whether VS's hook environment has it on PATH is unverified.
  - `git config core.hooksPath` is local and not versioned. It is a one-time manual step to document in CLAUDE.md
    Commands, and `git config` is not in the agent's allow list (`.claude/settings.local.json`).
- **(b) husky in `web/`**: rejected for cost. It needs `package.json` and lockfile changes. A fresh resolve crashes npm
  10.9 (CLAUDE.md). `.git` is one level above `web/`. It ends up setting the same `core.hooksPath`.
- **(c) PreToolUse on Bash `git commit`**: agent only. Its advantage is that the output reaches the agent (exit 2), but
  matching on the command string is brittle (`git -C … commit`, heredoc messages). At most an optional addition. With (a),
  a failed `git commit` already returns non-zero with the hook output to the agent's Bash, so the agent sees it anyway.
- Bypass: every commit-making skill forbids `--no-verify` and says to fix the failure and make a new commit
  (`10x-implement/SKILL.md:307`, `:408`; `10x-tdd/SKILL.md:266`; `10x-e2e/SKILL.md:276`, `:303`; `10x-archive/SKILL.md:201`).
  A `deny` rule for `git commit --no-verify` / `-n` is a cheap backstop; whether to add it is the plan's choice.
- Staged vs working tree: a pre-commit should classify from `git diff --cached --name-only --diff-filter=ACMR`, but the
  tools read the working tree. With partial staging (`10x-implement/SKILL.md:263`, "commit only touched files") the gate
  checks bytes that differ from the commit. Options: `git stash push --keep-index --include-untracked` around the checks
  (restore can conflict), refusing when a staged file also has unstaged changes, or documenting the mismatch.
- The pre-commit must reuse the MSB3021/3026/3027 lock skip (`end-of-turn.mjs:76-79`) and the
  `UPDATE_CONTRACT_FIXTURES` removal (`:23`).

### Break-check candidates (the intent: "gates must actually crack on a deliberately broken file")

Mutations already proven red in earlier phases (`test-plan.md` §6.7). They are the cheapest way to prove each gate fires:

- **Build/nullability:** add a nullable dereference or a `!`-free `string?` → `string` assignment in an `Api/*.cs` file
  → CS8600/CS8602 warning blocks.
- **#1:** rename a DTO field (Phase 1: red `dotnet test`) and hand-edit a fixture value (it must turn the .NET gate red
  once fixtures route to it).
- **#2:** drop `!a.IsPostAdd` in `SessionPool.LoadAsync` (Phase 2 M3 → red `SelectionSignalIntegrityTests`).
- **#5:** an unmarked `IgnoreQueryFilters()` in app code (→ red `BarrierGuardTests`, needs no Docker).
- **Web:** an ESLint error in a `.ts`, a template type error, negating `openTestId` in the library template (Phase 1 →
  red matrix).
- **Docker down:** the pre-commit must block with a clear message, not pass.

## Code References

- `.claude/settings.json:1-19`: hook registration (PostToolUse 30 s, Stop 180 s)
- `.claude/hooks/lint-edited-file.mjs:24-31`: scope and exit-2 signal
- `.claude/hooks/end-of-turn.mjs:17`: one-retry guard
- `.claude/hooks/end-of-turn.mjs:22-23`: `UPDATE_CONTRACT_FIXTURES` removed
- `.claude/hooks/end-of-turn.mjs:40-56`: changed-set and branch classification
- `.claude/hooks/end-of-turn.mjs:85-86`: `dotnet test` only with Docker, "left to the commit gate"
- `.gitattributes:1-2`: only the contract fixtures pinned to LF
- `tests/rewise.Tests/BarrierGuardTests.cs:51-58`: scanned scope
- `tests/rewise.Tests/ApiFactory.cs:24`, `tests/rewise.Tests/PostgresFixture.cs:11`, `docker-compose.yml:5`: `postgres:18`, tied only by comments
- `.claude/skills/10x-configure-hook/SKILL.md:13`, `:71-79`: recommends pre-commit, does not write it; moment map
- `.claude/skills/10x-implement/SKILL.md:295-307`: per-phase commits inside the turn, no `--no-verify`

## Architecture Insights

- The moment map from `/10x-configure-hook` (`SKILL.md:71-79`) fits the measured costs:
  - per edit: one file's ESLint, in seconds;
  - end of turn: changed-scope typecheck, lint and tests, about 20–40 s;
  - pre-commit: the full §5 set for the staged scope, about 60 s warm.
  - Nothing measured is slow enough to need a pre-push moment, and there is no push in this phase anyway.
- The pre-commit is the only gate that is not best-effort. The Stop hook deliberately lets the agent finish after one
  retry and skips Docker-dependent tests. The commit is therefore the point where "Docker down" must block instead of skip.
- Git hook output goes to whoever runs `git commit`: the agent's Bash tool result, or the VS/terminal user. The exit-2 rule
  of Claude Code hooks does not apply there.

## Historical Context (from prior changes)

- Commit `6099282` (2026-10-03): the agent hooks, done outside any change folder; the message claims 24 proven cases.
  - Supported for the scripts' existence and behaviour as read.
  - The "24 cases" proof is not in the repository, so it could not be checked.
- `test-plan.md:96` ("hooki agenta | none yet"): **contradicted** by `6099282`.
- `test-plan.md:112` (§5, "hook po edycji + pre-commit | recommended after Phase 5"): supported. The hook half exists
  and the pre-commit half does not.
- `test-plan.md` §4 (17 Vitest specs): stale count. The current `ng test` run has 20 files / 253 tests. The backend
  classes listed in §4 still hold.
- `context/archive/2026-09-29-local-dev-environment/plan.md` mentions hooks; it does not establish a pre-commit decision
  (only the grep hit was inspected).

## Related Research

- `context/changes/testing-generation-failure-paths/research.md`: Phase 4. Its tests are part of `dotnet test` and add no
  Docker-free path.

## Open Questions

1. **Docker down at commit**: block (recommended; the Stop hook already defers to this gate) or warn? This is the author's
   choice. It affects every author commit made while Docker Desktop is off.
2. **Partial staging**: stash-keep-index, refuse on mixed files, or document the mismatch.
3. **Scope at commit**: always run the full §5 set (about 60 s), or keep the branch classification of the Stop hook? A
   `.cs`-only commit would skip about 36 s of web gates, and a web-only commit about 25 s of .NET gates.
4. Does VS 2022 run `core.hooksPath` hooks with `node` on PATH? This needs one manual commit from VS to confirm.
5. What Claude Code does when the Stop hook hits its 180 s timeout (assumed: non-blocking). This is unverified, and
   relevant only if the tools hang.
6. Whether to fold `docker-compose.yml` and `.dockerignore` changes into the .NET branch. The first is cheap, since the
   tag mismatch is a test-time failure. The second has no test today.
