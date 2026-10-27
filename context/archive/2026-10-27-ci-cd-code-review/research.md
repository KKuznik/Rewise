---
date: 2026-10-27T10:39:53+01:00
researcher: Claude (Opus 5.5)
git_commit: 39b3ee3
branch: main
repository: rewise (local, no remote)
topic: "What exists, what is missing and what conflicts for a first GHA AI code-review workflow (requirements.md)"
tags: [research, ci, github-actions, code-review, composite-action, ai-reviewer]
status: complete
last_updated: 2026-10-27
last_updated_by: Claude (Opus 5.5)
---

# Research: first CI/CD workflow for PR code reviews

**Date**: 2026-10-27T10:39:53+01:00
**Researcher**: Claude (Opus 5.5)
**Git Commit**: 39b3ee3 (working tree has untracked `.claude/config-templates/`, `.claude/prompts/m5l*`, `docs/`)
**Branch**: main
**Repository**: rewise — local repository, `git remote -v` prints nothing

## Research Question

Given `context/changes/ci-cd-code-review/requirements.md`, what does the repository
already provide for a GitHub Actions workflow that reviews every new PR with an AI
agent (composite action, PR comment, `ai-cr:passed`/`ai-cr:failed` labels, retry on
`ai-cr:review`), what is missing, and which project rules or template details
constrain the plan?

## Summary

1. **The workflow and composite action exist only as course templates.** In the
   inspected tree there is no `.github/` directory; the two starting points are
   `.claude/config-templates/m5l3-review.yml.template` (workflow) and
   `m5l3-action.yml.template` (composite action). Both are untracked.
2. **The reviewer the action runs does not exist.** The action executes
   `$GITHUB_ACTION_PATH/dist/review.js` (`m5l3-action.yml.template:55`). A search of the
   repository (excluding `node_modules`, `bin`, `obj`, `.git`) found no `review.js`, no
   AI SDK / OpenRouter code and no `review-schema.ts`; the only hits for those names are
   prompts, a course text and skill docs. The M5L2 step that would build it
   (`.claude/prompts/m5l2-agent.md`, `<reviewer-dir>/src/index.ts`) was not done in this
   repo. Only the contract template `m5l2-review-schema.ts.template` exists.
3. **`requirements.md` is incomplete compared with its source.** Line 16 still holds the
   literal placeholder `{{CR_CRITERIA}}`, and the `## Verdict` section of
   `.claude/prompts/m5l3-requirements.md` (binding `pass|fail`, merge gate reads only
   `verdict`) is missing. The six criteria are present in the source prompt and in the
   schema template.
4. **The templates target `master`; this repo's only branch is `main`**
   (`m5l3-review.yml.template:10`; `git branch -a` → `* main`).
5. **The local-only rule blocks running it.** CLAUDE.md "Local-only until the final phase"
   forbids `git push` until the author lifts it, and there is no remote. The workflow can
   be written and linted locally but cannot run on a PR in this phase.
6. **Two template behaviours weaken the merge gate** (inference from GitHub Actions
   semantics, not observed in a run here): workflow-level `cancel-in-progress` combined
   with a `labeled` trigger lets an unrelated label cancel a running review, and a
   skipped `review` job is reported as a skipped check, which branch protection treats as
   passing. Details below.

## Detailed Findings

### Requirements vs. their source

- `context/changes/ci-cd-code-review/requirements.md:16` — `{{CR_CRITERIA}}` placeholder,
  not substituted.
- `.claude/prompts/m5l3-requirements.md` — the source carries six criteria (implementation
  correctness, idiomaticity, complexity, test/risk coverage, documentation, security and
  safety, 1–10 each) and a `## Verdict` section: binding `verdict: pass | fail` next to six
  scores and a Markdown `summary`; "the merge gate reads only `verdict`".
- `.claude/prompts/m5l3-cicd.md` — the intended plan step says "Start from
  `m5l3-review.yml.template` and `m5l3-action.yml.template`".
- Open in the requirements: "pull request description (?? cost tradeoff)". The action
  template already makes `pr-body` optional with default `""`
  (`m5l3-action.yml.template:16-19`) while the workflow template passes it
  (`m5l3-review.yml.template:46`).

### Workflow template (`.claude/config-templates/m5l3-review.yml.template`)

- Trigger `pull_request` on `branches: [master]`, types `opened, synchronize, reopened,
  labeled` (`:8-11`). Uses `pull_request`, not `pull_request_target`, so a fork PR runs
  without secrets and with a read-only token — safe, but the review then fails on the
  missing key (no fork handling in the template).
- Permissions `contents: read`, `pull-requests: write`, `issues: write` (`:13-16`).
- Concurrency `ai-review-<PR number>`, `cancel-in-progress: true` at workflow level
  (`:18-20`); job filter `if: github.event.action != 'labeled' || label == 'ai-cr:review'`
  (`:24`).
- Diff: `actions/checkout` pinned to a SHA with `fetch-depth: 0`, then
  `git diff "origin/$BASE_REF...HEAD" > $RUNNER_TEMP/pr.diff` (`:30-37`). No size limit or
  truncation; diff size drives token cost.
- Review: local action `./.github/actions/ai-reviewer` with
  `secrets.LLM_PROVIDER_API_KEY`, title, body, diff file (`:39-47`).
- Comment and label (`:49-61`): builds `## AI Code Review: <verdict>` + `summary`, posts a
  **new** comment on every run (`gh pr comment`, no update of a previous one), creates
  both labels with colours `0E8A16`/`B60205` (`--force`), swaps passed/failed, removes
  `ai-cr:review`.
- Gate (`:63-67`): fails the job unless `verdict = pass`.

### Composite action template (`.claude/config-templates/m5l3-action.yml.template`)

- Inputs `api-key` (required), `pr-title` (required), `pr-body` (optional), `diff-file`
  (required), `model` (default `z-ai/glm-5.3`) (`:9-26`).
- `actions/setup-node` pinned, Node 24 (`:39-41`). Local machine has Node v22.12.0.
- Untrusted PR text passes through `env`, not interpolated into the script (`:46-52`).
- Contract with the reviewer: `node $GITHUB_ACTION_PATH/dist/review.js` reads `DIFF_FILE`,
  `PR_TITLE`, `PR_BODY`, `REVIEW_MODEL`, `LLM_PROVIDER_API_KEY` from env and prints JSON
  to stdout; the action validates `verdict ∈ {pass, fail}` and exposes `verdict` and
  `review-file` (`:4-5`, `:53-58`). No install step: the reviewer must be a
  self-contained, already built bundle (or the plan adds `npm ci` + build to the action).

### Review contract (`.claude/config-templates/m5l2-review-schema.ts.template`)

- zod schema with six numeric scores, `verdict: enum(pass, fail)`, `summary: string`
  (`:16-61`); Polish system prompt (`:7-12`); scores are plain `z.number()` with the 1–10
  range only in descriptions (`:14-15`). JSON Schema draft-07 export (`:63-64`).
- This is the single contract the action's verdict check and the comment step read
  (`verdict`, `summary`).

### Gate weaknesses in the templates (inference, to be verified in the plan)

- **Unrelated label cancels a review.** Concurrency is evaluated for the run before the
  job `if` (`:18-24`). Adding any label during a running review queues a run in the same
  group and, with `cancel-in-progress: true`, cancels the in-flight review; the new run's
  job is then skipped. Labels the workflow itself adds via `GITHUB_TOKEN` do not start new
  runs (GitHub rule for `GITHUB_TOKEN` events).
- **Skipped job reads as success.** A run skipped by the job `if` reports the `review`
  check as skipped; GitHub branch protection treats skipped required checks as passing.
  An unrelated label on a PR with a failing review could therefore produce a green-looking
  latest check. Mitigation options: job-level concurrency, or a filter that never yields a
  skipped required check (e.g. a separate trigger workflow, or always run and decide inside).
- **Comment noise.** Each run posts a new comment; retries accumulate comments.

### Project rules that bound the plan

- **Local-only phase** — CLAUDE.md "Local-only until the final phase": no `git push`; no
  remote exists. Memory `local-only-phase` repeats it. The plan must either keep the change
  to local authoring + local validation (e.g. `actionlint`, running `dist/review.js`
  against a local diff) or record the author lifting the rule.
- **Model key rule** — CLAUDE.md "No global model key" is scoped to FR-007 generation in
  the app ("Every generation uses the key of the article's owner… no … env var … supplies
  a model key"). A repository secret `LLM_PROVIDER_API_KEY` for a CI tool is outside the
  app, but the plan should say so explicitly and keep it out of `appsettings*`, Compose and
  the image, so a later review does not read it as a violation.
- **"Tokens live in env vars"** — the key enters only as a GitHub secret, never committed.
- **Commit gate scope** — `.githooks/gates.mjs:58-64`: the .NET branch matches
  `.cs/.csproj/.sln/.props/.targets/appsettings*.json` outside `web/`; the web branch is
  `web/**` (non-`.md`). Files under `.github/` match neither, so the pre-commit gate runs
  nothing for them; a reviewer project placed outside `web/` gets no lint/test gate unless
  the plan adds one.
- **Test plan** — `context/foundation/test-plan.md:114` lists CI as "planned (F-01, poza
  tym planem)"; `:102` "Provider/platform: none — faza lokalna, brak GitHub/Azure". This
  change is the first CI in the repo and should update that row when done.
- **Deploy plan** — `context/deployment/deploy-plan.md` step 8 (OIDC CI for deploy) is a
  separate, still-deferred item; this review workflow needs no Azure credential.

### Alternative already vendored

- `.claude/skills/10x-impl-review-ci/references/workflow-template.yml` is a different
  workflow (Claude Code Action running `/10x-impl-review-ci`, `ANTHROPIC_API_KEY`, commits a
  review file back). It reviews against `plan.md`, not the six criteria — not a fit for these
  requirements, but a reference for label-driven re-evaluation (`labeled`/`unlabeled`).

## Code References

- `.claude/config-templates/m5l3-review.yml.template:8-11` — triggers, `master`
- `.claude/config-templates/m5l3-review.yml.template:18-24` — concurrency + job filter
- `.claude/config-templates/m5l3-review.yml.template:34-37` — diff computation
- `.claude/config-templates/m5l3-review.yml.template:49-67` — comment, labels, gate
- `.claude/config-templates/m5l3-action.yml.template:9-26` — inputs, default model
- `.claude/config-templates/m5l3-action.yml.template:53-58` — `dist/review.js` contract
- `.claude/config-templates/m5l2-review-schema.ts.template:16-61` — review schema
- `.claude/prompts/m5l3-requirements.md` — full requirements incl. criteria and Verdict
- `.claude/prompts/m5l2-agent.md` — the not-yet-built reviewer agent (AI SDK 7, OpenRouter, zod)
- `context/changes/ci-cd-code-review/requirements.md:16` — unfilled placeholder
- `.githooks/gates.mjs:58-64` — commit-gate scope
- `context/foundation/test-plan.md:102,114` — CI marked planned / no platform

## Architecture Insights

- The template split is: workflow = triggers, permissions, diff, side effects, gate;
  composite action = runtime setup + reviewer invocation + verdict validation. The
  reviewer itself is a third piece (a Node bundle) with a JSON-on-stdout contract defined
  by the schema template. This matches the "composite action so the main workflow is easy
  to reason about" requirement.
- The project's boundary rules (frontend has its own `package.json`, no shared DTO
  project) suggest the reviewer gets its own directory and `package.json`, not a place
  inside `web/`.

## Historical Context (from prior changes)

- No prior change under `context/changes/` or `context/archive/` covers CI (search for
  "github actions", ".github/workflows", "CI" in `context/**/*.md`).
- `context/archive/2026-10-05-testing-local-quality-gates/` (test-plan phase 5) chose
  local gates explicitly "bez CI" because of the local-only phase
  (`context/foundation/test-plan.md:80`).

## Related Research

Not applicable — no earlier research on CI or the reviewer agent in this repo.

## Open Questions

1. **Reviewer scope.** Build the M5L2 reviewer (`dist/review.js`) inside this change, or
   treat it as a prerequisite change? The workflow cannot produce a verdict without it.
2. **Where it runs in the local-only phase.** Author-only write-and-validate locally, or
   lift the no-push rule for a GitHub repo now? Also: which repo name/branch (`main`).
3. **Fill `requirements.md`.** Substitute `{{CR_CRITERIA}}` and restore the `## Verdict`
   section from `.claude/prompts/m5l3-requirements.md`.
4. **PR description** — pass it (more context, more tokens) or not; and whether to cap the
   diff size.
5. **Gate hardening** — fix the concurrency/skipped-check behaviour, and update one
   sticky comment instead of posting a new one each run?
6. **Model and provider** — template default `z-ai/glm-5.3` via OpenRouter; the app uses
   OpenAI. Confirm provider and who pays (a repository secret, not the app's account keys).
