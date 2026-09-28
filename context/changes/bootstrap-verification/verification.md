---
bootstrapped_at: 2026-09-18T18:40:46Z
starter_id: dotnet
starter_name: ".NET (ASP.NET Core webapi)"
project_name: rewise
language_family: multi
package_manager: dotnet
cwd_strategy: subdir-then-move
bootstrapper_confidence: verified
phase_3_status: ok
audit_command: "null"
---

## Hand-off

Source file: `context/foundation/tech-stack.md`.

Note: the skill was invoked with the argument `@tech-stack.md`, which does not resolve
to a file at the repository root. The canonical hand-off at
`context/foundation/tech-stack.md` was used instead (same basename).

Verbatim hand-off frontmatter:

```yaml
starter_id: dotnet
package_manager: dotnet
project_name: rewise
hints:
  language_family: multi
  team_size: solo
  deployment_target: azure-app-service
  ci_provider: github-actions
  ci_default_flow: auto-deploy-on-merge
  bootstrapper_confidence: verified
  path_taken: custom
  quality_override: false
  self_check_answers:
    typed: true
    from_official_starter: true
    conventions: true
    docs_current: true
    can_judge_agent: false
  has_auth: true
  has_payments: false
  has_realtime: false
  has_ai: true
  has_background_jobs: true
```

### Why this stack (verbatim from hand-off body)

Solowy autor buduje po godzinach trzytygodniowe MVP z kontami, generowaniem
pytań przez LLM i długim przetwarzaniem w tle. Wybór .NET + Angular pochodzi od
autora, nie z domyślnych ustawień rejestru: ASP.NET Core webapi jest sprawdzoną
domyślną kartą dla web + .NET i przechodzi wszystkie cztery bramki przyjazności
dla agentów, Angular przechodzi je tak samo. Wiodącym szkieletem jest backend,
bo mieszka w nim wszystko nośne — izolacja danych między kontami (FR-003),
wołanie modelu (FR-007) i reguła doboru pytań z historii odpowiedzi. Angular
dokładany jest osobno jedną komendą oficjalnego CLI. Koszt tej decyzji został
nazwany wprost: dwa runtime'y, dwa szkielety i przekazywanie tokenu przez
granicę, zanim powstanie pierwszy widoczny przepływ — autor przyjął go
świadomie. Cel wdrożenia to pierwsza domyślna wartość karty, bo rozstrzygnięcie
odłożono; zamyka to otwarte pytanie nr 5 z PRD. Preferencja Postgresa oznacza
podmianę dostawcy EF Core na Npgsql przy pierwszym podpięciu bazy. W samoocenie
autor zaznaczył, że nie rozpozna jeszcze, kiedy agent odchodzi od praktyki tego
stacku — to luka do pokrycia plikiem instrukcji projektu.

### Scope note: Angular was not scaffolded

The hand-off rationale describes a two-framework stack (.NET backend + Angular
frontend). The registry card for `starter_id: dotnet` carries a single
`cmd_template` (`dotnet new webapi`), so this run scaffolded the ASP.NET Core
backend only. Adding the Angular frontend is a separate official-CLI command
(`ng new`) that bootstrapper does not run — consistent with the hand-off's own
sentence "Angular dokładany jest osobno jedną komendą oficjalnego CLI".

## Pre-scaffold verification

| Signal        | Value                                       | Severity | Notes                                                                                           |
| ------------- | ------------------------------------------- | -------- | ----------------------------------------------------------------------------------------------- |
| npm package   | not run                                     | n/a      | Non-JS starter; `cmd_template` invokes `dotnet new`, not an npm `create-*` CLI                     |
| GitHub repo   | `dotnet/aspnetcore` last pushed 2026-09-18  | fresh    | Derived, not read from the card: `docs_url` is `learn.microsoft.com/aspnet/core`, not a GitHub URL |
| Card metadata | `last_updated: 2026-04-18` (registry field) | aged     | Registry bookkeeping, not a live upstream signal; recorded for completeness                       |

No stale signal on the live check. Proceeded without a heads-up warning.

## Scaffold log

**Resolved invocation**: `dotnet new webapi -n rewise -o .bootstrap-scaffold --no-restore`
**Strategy**: subdir-then-move
**Exit code**: 0
**Files moved**: 6
**Conflicts (.scaffold siblings)**: none
**.gitignore handling**: absent in scaffold
**.bootstrap-scaffold cleanup**: deleted

### Deviation from the literal substitution rule

`scaffold-merge.md` specifies `{name}` → `.bootstrap-scaffold` and states that
`project_name` is not a substitution input. Applied literally to this card, the
command is `dotnet new webapi -n .bootstrap-scaffold --no-restore`. That rule is
written for CLIs where the name argument only names a directory. For `dotnet new`,
`-n` also sets the assembly name, root namespace, and csproj filename.

A dry run in a scratch directory confirmed the literal form produces:

```
.bootstrap-scaffold/.bootstrap-scaffold.csproj
.bootstrap-scaffold/.bootstrap-scaffold.http
```

— a dot-prefixed (hidden) project file with `.bootstrap-scaffold` as the assembly
and namespace name, which would have survived the move-up into the project root.

The invocation was therefore split: `-n rewise` (from the hand-off's
`project_name`) for the project identity, `-o .bootstrap-scaffold` for the temp
output directory. This preserves the strategy's intent — scaffold into a temp
dir, then apply the conflict matrix — while producing correctly-named artifacts.
Flagged here because it is a deviation from the reference, and because the
`dotnet` card would benefit from an explicit `cwd_strategy` entry or an
`-o`-aware `cmd_template` in a future registry revision.

### File-by-file move log

| File                             | Resolution     |
| -------------------------------- | -------------- |
| `Program.cs`                     | moved silently |
| `Properties/launchSettings.json` | moved silently |
| `appsettings.Development.json`   | moved silently |
| `appsettings.json`               | moved silently |
| `rewise.csproj`                  | moved silently |
| `rewise.http`                    | moved silently |

No path under `context/` appeared in the scaffold, so the drop rule did not fire.
`context/` and `CLAUDE.md` in the working directory are unchanged.

## Post-scaffold audit

**Tool**: skipped — no built-in audit tool for `multi`
**Reason**: `audit_commands[multi]` is `null` in `bootstrapper-config.yaml`; no single audit tool covers a multi-language stack.
**Recommended external tool**: once the Angular frontend lands, run the two ecosystem audits separately — `dotnet list package --vulnerable --include-transitive` for the backend and `npm audit` for the frontend.

### Informational extra (beyond the v1 contract)

The scaffolded tree is currently pure .NET, so the `dotnet` audit command was run
as an extra. This is not the contract-dispatched audit; `hints.language_family`
remains `multi` and the contract result above stands.

**Command**: `dotnet list package --vulnerable --include-transitive` (after `dotnet restore`)
**Exit code**: 0
**Summary**: 0 CRITICAL, 1 HIGH, 0 MODERATE, 0 LOW
**Direct vs transitive**: 0 direct / 1 transitive

#### HIGH findings

- **Microsoft.OpenApi** 2.0.0 — transitive, pulled in by `Microsoft.AspNetCore.OpenApi` 10.0.10 (the template's only direct `PackageReference`).
  - Advisory: GHSA-v5pm-xwqc-g5wc — <https://github.com/advisories/GHSA-v5pm-xwqc-g5wc>
  - Also surfaces at restore time as `warning NU1903`.
  - Fix version: not resolved by this run. Because the finding is transitive, the fix is
    either an updated `Microsoft.AspNetCore.OpenApi` or an explicit direct
    `PackageReference` to a patched `Microsoft.OpenApi` to override the resolved version.
  - Not applied — bootstrapper informs, it does not auto-patch.

Worth noting: this finding ships with the official template on the installed SDK
(10.0.302) on day one. It is not something the project introduced.

## Hints recorded but not acted on

| Hint                                     | Value                |
| ---------------------------------------- | -------------------- |
| bootstrapper_confidence                  | verified             |
| quality_override                         | false                |
| path_taken                               | custom               |
| team_size                                | solo                 |
| deployment_target                        | azure-app-service    |
| ci_provider                              | github-actions       |
| ci_default_flow                          | auto-deploy-on-merge |
| has_auth                                 | true                 |
| has_payments                             | false                |
| has_realtime                             | false                |
| has_ai                                   | true                 |
| has_background_jobs                      | true                 |
| self_check_answers.typed                 | true                 |
| self_check_answers.from_official_starter | true                 |
| self_check_answers.conventions           | true                 |
| self_check_answers.docs_current          | true                 |
| self_check_answers.can_judge_agent       | false                |

No CI/CD files, auth wiring, background-job infrastructure, or AI-integration
scaffolding were generated. `has_auth`, `has_ai`, and `has_background_jobs` are
recorded for a later skill to act on.

`self_check_answers.can_judge_agent: false` is the gap the hand-off body itself
names — the author does not yet expect to recognise when an agent drifts from
this stack's practice. That is an argument for the project-instructions file
(`AGENTS.md` / `CLAUDE.md`), which v1 deliberately does not generate.

## Next steps

Next: a future skill will set up agent context (CLAUDE.md, AGENTS.md). For now, your project is scaffolded and verified — happy hacking.

Useful manual steps in the meantime:
- `git init` (if you have not already) to start your own repo history. This directory is not currently a git repository.
- Review any `.scaffold` siblings the conflict policy created and decide which version of each file to keep. (None were created this run.)
- Address audit findings per your project's risk tolerance — the full breakdown is in this log.
- Add the Angular frontend with the official CLI when you are ready; this run covered the backend only.
- Swap the EF Core provider to Npgsql when the database is first wired, per the hand-off's Postgres preference.
