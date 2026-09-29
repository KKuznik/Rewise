# Local Dev Environment (F-03) — Plan Brief

> Full plan: `context/changes/local-dev-environment/plan.md`

## What & Why

Give the API a local Postgres and a working migration pipeline so S-01 can add the first real tables (accounts, the `/api` group). Everything stays local (company machine), but it mirrors the deploy path: same Postgres major version as Neon, same image, migrations as a separate step.

## Starting Point

A .NET 8 minimal API with only `/health`, a working `Dockerfile`, and no data layer, Compose file, secrets setup or tests. The .NET 8 switch from the roadmap scope is already done; the repo is already a git repository.

## Desired End State

`docker compose up -d` starts Postgres 18; F5 in VS reads the connection string from user-secrets and logs whether the database is reachable; `dotnet ef database update` applies an empty `InitialBaseline`; `docker compose --profile full up` runs the API image against the same database; `dotnet test rewise.sln` proves migrations apply to a fresh Postgres 18.

## Key Decisions Made

| Decision | Choice | Why (1 sentence) |
| --- | --- | --- |
| Postgres version | 18 | Neon's default for new projects since 2026-06-05; local must match the major version. |
| Naming convention | snake_case globally (`EFCore.NamingConventions`) | Matches `is_post_add` in CLAUDE.md and keeps hand-written SQL unquoted. |
| First migration | Empty `InitialBaseline` | Proves tool → Npgsql → DB → history end to end before S-01 adds tables. |
| DB connectivity proof | Development-only startup log via `CanConnectAsync` | `/health` must stay DB-free so production probes never wake Neon. |
| Extra scope | pgAdmin in a `tools` profile; no model key yet | GUI without installs; the LLM provider (S-02) is undecided. |
| Tests | xUnit + Testcontainers now | The integration-test pattern is ready before S-01 needs it for FR-003. |
| Test layout | `tests/rewise.Tests` + `DefaultItemExcludes` + `rewise.sln` | Keeps `rewise.csproj`, Dockerfile and launch profiles at the root untouched. |
| Connection string key | `ConnectionStrings:Rewise` everywhere | One name for user-secrets, Compose env, and the future Container Apps secret. |

## Scope

**In scope:** Compose (`postgres`, `pgadmin`@`tools`, `api`@`full`); `.env.example` and ignore rules; EF Core 8 + Npgsql packages and local `dotnet-ef` 8.0.x; `UserSecretsId`; empty `RewiseDbContext`; fail-fast on missing connection string; Dev connectivity log; `InitialBaseline`; test project + solution; CLAUDE.md and roadmap-unknown updates.

**Out of scope:** domain tables, auth, `/api` group; model key; any DB check in `/health`; `Database.Migrate()` in the app; `src/` layout move; Neon, CI, any push.

## Architecture / Approach

Host loop: VS (F5) → user-secrets `ConnectionStrings:Rewise` → `localhost:5432` → Compose `postgres:18`. Image loop: Compose `api` (profile `full`) → env `ConnectionStrings__Rewise` → `postgres:5432`. Schema changes only through `dotnet ef database update` (local tool 8.0.x); tests apply migrations themselves against a Testcontainers Postgres 18.

## Phases at a Glance

| Phase | What it delivers | Key risk |
| --- | --- | --- |
| 1. Compose and env hygiene | Postgres 18 + pgAdmin, `.env` kept out of git and the image | `postgres:18` volume path differs from older images |
| 2. EF Core + Npgsql wiring | DbContext, user-secrets, Dev log, applied baseline | Global `dotnet-ef` 10.x vs EF Core 8 — local tool must win |
| 3. `full` profile | API image running against Compose Postgres | Config via env var only; Production mode hides Swagger |
| 4. Integration test project | `dotnet test rewise.sln` green on Testcontainers | Root csproj glob swallowing `tests/`; bare `dotnet build` hits MSB1011 |
| 5. Documentation | CLAUDE.md commands/conventions, roadmap unknowns closed | Docs drifting from the real commands |

**Prerequisites:** Docker Desktop running; .NET 8 SDK (present: 8.0.425); VS 2022.
**Estimated effort:** ~1–2 sessions across 5 small phases.

## Open Risks & Assumptions

- Exact 8.0.x package versions are resolved at implementation time; the vulnerability audit must stay clean.
- The `full` profile runs in Production mode, so it proves the image starts with configuration but not a live DB query — the first DB-using endpoint (S-01) closes that.
- Build/test commands change to `dotnet build rewise.sln` / `dotnet test rewise.sln`.

## Success Criteria (Summary)

- One command brings up the database; F5 confirms the connection in the log.
- `dotnet ef database update` applies the baseline; `dotnet test rewise.sln` is green.
- The same image runs locally against the same database, with no secrets in git or the image.
