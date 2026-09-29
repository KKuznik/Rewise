# Local Dev Environment (F-03) Implementation Plan

## Overview

Give the API a local database: Postgres 18 in Docker Compose, EF Core 8 + Npgsql wired into `Program.cs` with a snake_case naming convention and an empty baseline migration, a Compose `full` profile that runs the API image against that database, and a first integration test on Testcontainers. This is roadmap F-03; it unlocks S-01 (first real tables, accounts, the `/api` group).

## Current State Analysis

- `rewise.csproj` targets `net8.0` with one package (`Swashbuckle.AspNetCore` 10.2.3); no data access, no `UserSecretsId`, no tests. The .NET 8 switch listed in the roadmap scope is already done (roadmap F-03, "Zrobione 2026-09-28").
- `Program.cs` has `UseForwardedHeaders`, Swagger in Development, and one endpoint: `/health` (`Program.cs:36`). No DbContext.
- `Dockerfile` builds on `sdk:8.0`, runs on `aspnet:8.0`, port 8080, non-root. `COPY . .` sends the whole context minus `.dockerignore`.
- No `docker-compose.yml`, no `.env`.
- Tooling on the machine: SDKs 8.0.425 and 9.0.316 (no `global.json`, so builds run on SDK 9 against `net8.0` — fine); Docker 28.5.1, Compose v2.40.2; **global `dotnet-ef` is 10.0.2**, which does not match EF Core 8.
- Git repository exists (`main`, one commit), so the roadmap's "git init before or after F-03?" unknown is resolved.

## Desired End State

- `docker compose up -d` starts a healthy `postgres:18` bound to `127.0.0.1`, data in a named volume; `docker compose --profile tools up -d` adds pgAdmin; `docker compose --profile full up -d --build` also runs the API image on `127.0.0.1:8080` pointed at the Compose database.
- F5 in Visual Studio (`http` profile) reads the connection string from `dotnet user-secrets` and logs one line saying whether Postgres is reachable; `/health` answers 200 regardless.
- `dotnet tool restore && dotnet ef database update` applies `InitialBaseline` to an empty database; a second run is a no-op. Nothing calls `Database.Migrate()` in `Program.cs`.
- `dotnet test rewise.sln` runs an integration test that starts a throwaway Postgres 18 via Testcontainers, applies all migrations and asserts the baseline is recorded.
- CLAUDE.md documents the new commands and conventions.

### Key Discoveries:

- Neon defaults new projects to **Postgres 18** since 2026-06-05 (neon.com/docs/changelog/2026-06-05); local must match the major version (infrastructure.md "Aktualizacja 2026-09-28", point 3).
- The `postgres:18` image moved `PGDATA` to a version-specific subdirectory; the named volume must mount at `/var/lib/postgresql`, not `/var/lib/postgresql/data` (the pre-18 convention now fails at startup).
- `.dockerignore` does not exclude `.env`, so `COPY . .` (`Dockerfile:9`) would copy the Compose password into the build stage.
- `.gitignore` ignores `.env.*`, which would also swallow a committed `.env.example`.
- `/health` is what Container Apps probes hit (CLAUDE.md, infrastructure.md "Nieznane niewiadome"); if it touched the database, every probe would wake Neon (auto-suspend after 5 min) and burn CU-hours — so connectivity is proven elsewhere.
- `rewise.csproj` sits at the root and globs `**/*`; a test project under `tests/` would be compiled and published into the API unless excluded via `DefaultItemExcludes`.
- With both `rewise.sln` and `rewise.csproj` at the root, bare `dotnet build`/`dotnet test` fail with MSB1011; `dotnet run` and `dotnet ef` still resolve `rewise.csproj` (they look for project files only).
- EF Core design-time tools build the host through `Program.cs` and stop at `builder.Build()`, so code placed after `Build()` (the Development connectivity check) never runs under `dotnet ef`.

## What We're NOT Doing

- No domain tables, no accounts, no `/api` group, no auth — S-01.
- No LLM model key or placeholder config key — the provider is undecided (roadmap question 11, S-02).
- No database probe in `/health`, no `/health/db` endpoint.
- No `Database.Migrate()` anywhere in the app; migrations in tests are applied by the test itself.
- No move to a `src/` + `tests/` layout — `rewise.csproj` stays at the root.
- No Neon project, no connection-timeout tuning for Neon wake-up — F-01.
- No CI; no `git push`, no `docker push`.

## Implementation Approach

Build bottom-up so each phase is verifiable on its own: database container first, then the app talking to it from the host (the author's daily loop), then the same image running inside Compose (the local stand-in for the deploy path), then an automated test pinning the migration pipeline, then docs. One connection-string key — `ConnectionStrings:Rewise` — is used everywhere: user-secrets on the host, `ConnectionStrings__Rewise` in Compose, and later a Container Apps secret.

## Critical Implementation Details

- **Package versions move together.** `Npgsql.EntityFrameworkCore.PostgreSQL`, `Microsoft.EntityFrameworkCore.Design`, `EFCore.NamingConventions` and the local `dotnet-ef` tool must all be on the latest 8.0.x of the same EF Core 8 line; resolve the concrete versions at implementation time and pin them exactly. Never 9.x or 10.x while on `net8.0`.
- **Local tool beats global.** With `.config/dotnet-tools.json` present, `dotnet ef` runs the manifest's 8.0.x tool, not the global 10.0.2 — run `dotnet tool restore` first; `dotnet ef --version` must report 8.0.x.

## Phase 1: Compose and env hygiene

### Overview

A local Postgres 18 (and optional pgAdmin) that starts with one command, with secrets kept out of git and out of the image build context.

### Changes Required:

#### 1. Compose file

**File**: `docker-compose.yml`

**Intent**: Define the local dependencies. Postgres is the default service; pgAdmin is opt-in so daily `up -d` stays lean.

**Contract**:
- Project name `rewise`.
- Service `postgres`: image `postgres:18`; `POSTGRES_USER`/`POSTGRES_PASSWORD`/`POSTGRES_DB` from `.env`; port `127.0.0.1:${POSTGRES_PORT:-5432}:5432`; named volume `rewise-pgdata` mounted at `/var/lib/postgresql`; healthcheck `pg_isready -U $POSTGRES_USER -d $POSTGRES_DB`.
- Service `pgadmin` in profile `tools`: image `dpage/pgadmin4`; login from `.env` (`PGADMIN_DEFAULT_EMAIL`, `PGADMIN_DEFAULT_PASSWORD`); port `127.0.0.1:5050:80`; named volume `rewise-pgadmin`; `depends_on` postgres healthy.
- Every published port binds to `127.0.0.1` only.

#### 2. Env template and ignore rules

**Files**: `.env.example`, `.gitignore`, `.dockerignore`

**Intent**: Give a committed template for the uncommitted `.env`, and make sure neither git nor the Docker build context sees the real one.

**Contract**:
- `.env.example` lists every variable used by Compose with placeholder values and a one-line comment "copy to .env".
- `.gitignore`: add `!.env.example` after the existing `.env.*` line.
- `.dockerignore`: add `.env`, `.env.*`, `docker-compose.yml`.

### Success Criteria:

#### Automated Verification:

- `docker compose config` parses without errors (with `.env` copied from `.env.example`)
- `git check-ignore .env` reports it ignored and `git check-ignore .env.example` reports it not ignored
- `docker compose up -d` brings `postgres` to `healthy`
- `docker compose exec postgres psql -U <user> -d <db> -c "select version()"` reports PostgreSQL 18.x

#### Manual Verification:

- `docker compose --profile tools up -d` opens pgAdmin at `http://127.0.0.1:5050` and it connects to host `postgres`
- `docker compose down` followed by `up -d` keeps data (named volume survives)

**Implementation Note**: After completing this phase and all automated verification passes, pause here for manual confirmation from the human that the manual testing was successful before proceeding to the next phase.

---

## Phase 2: EF Core + Npgsql wiring

### Overview

The API knows about the database: DbContext registered, connection string from user-secrets, a Development-only connectivity log, and an empty baseline migration applied by the EF tool.

### Changes Required:

#### 1. Packages, secrets id and local tool

**Files**: `rewise.csproj`, `.config/dotnet-tools.json`

**Intent**: Add the EF Core 8 + Npgsql stack and a pinned EF tool so migrations never run with a mismatched global tool.

**Contract**:
- Package references (exact latest 8.0.x): `Npgsql.EntityFrameworkCore.PostgreSQL`, `EFCore.NamingConventions`, `Microsoft.EntityFrameworkCore.Design` (with `PrivateAssets="all"`).
- `UserSecretsId` added (via `dotnet user-secrets init`).
- `.config/dotnet-tools.json` with `dotnet-ef` at the same 8.0.x as EF Core.

#### 2. DbContext

**File**: `Data/RewiseDbContext.cs`

**Intent**: The single EF Core context for the app, empty for now; S-01 adds the first `DbSet`.

**Contract**: `public sealed class RewiseDbContext(DbContextOptions<RewiseDbContext> options) : DbContext(options)`, namespace `rewise.Data`. No entities.

#### 3. Program.cs registration and Development check

**File**: `Program.cs`

**Intent**: Register the context with Npgsql and snake_case naming, refuse to start without a connection string, and in Development only log whether the database is reachable — without touching `/health` and without migrating.

**Contract**:
- Read `builder.Configuration.GetConnectionString("Rewise")`; if null or whitespace, throw `InvalidOperationException` whose message names the key and says how to set it (`dotnet user-secrets set "ConnectionStrings:Rewise" "..."`). No `!` operator.
- `AddDbContext<RewiseDbContext>(o => o.UseNpgsql(cs).UseSnakeCaseNamingConvention())`.
- After `builder.Build()`, only when `app.Environment.IsDevelopment()`: in a scope, `await db.Database.CanConnectAsync()` with a short timeout (~5 s); log `Information` "Postgres: connected" or `Warning` "Postgres: NOT connected (<reason>)". Never throws; the app starts either way.
- No `Database.Migrate()` / `MigrateAsync()`. `/health` unchanged.

#### 4. Baseline migration

**Files**: `Migrations/*_InitialBaseline.cs`, `Migrations/RewiseDbContextModelSnapshot.cs`

**Intent**: Prove the migration pipeline end to end before real tables exist.

**Contract**: generated by `dotnet ef migrations add InitialBaseline`; `Up`/`Down` empty. Not hand-edited.

### Success Criteria:

#### Automated Verification:

- `dotnet tool restore` succeeds and `dotnet ef --version` reports 8.0.x
- `dotnet build rewise.csproj` finishes with 0 warnings, 0 errors
- `dotnet list rewise.csproj package --vulnerable --include-transitive` reports no vulnerable packages
- `dotnet ef database update` on the empty Compose database applies `InitialBaseline`
- A second `dotnet ef database update` reports no migrations to apply
- `__EFMigrationsHistory` contains exactly one row, `…_InitialBaseline`
- `grep -rn "Migrate(" Program.cs` finds nothing

#### Manual Verification:

- F5 in Visual Studio 2022 (`http` profile) logs "Postgres: connected"; `rewise.http` `GET /health` returns 200
- With `docker compose stop postgres`, F5 logs "Postgres: NOT connected …" and `/health` still returns 200
- With the user-secret removed, startup fails with the message naming `ConnectionStrings:Rewise`

**Implementation Note**: After completing this phase and all automated verification passes, pause here for manual confirmation from the human that the manual testing was successful before proceeding to the next phase.

---

## Phase 3: `full` profile

### Overview

The same image that will be deployed runs locally against the Compose database — the local stand-in for the deploy path (roadmap F-01 risk mitigation).

### Changes Required:

#### 1. API service

**File**: `docker-compose.yml`

**Intent**: Build and run the API from `Dockerfile` next to Postgres, configured the way Container Apps will configure it (environment variable, not a file).

**Contract**:
- Service `api` in profile `full`: `build: .`; port `127.0.0.1:8080:8080`; `ConnectionStrings__Rewise=Host=postgres;Port=5432;Database=${POSTGRES_DB};Username=${POSTGRES_USER};Password=${POSTGRES_PASSWORD}`; `ASPNETCORE_ENVIRONMENT` left at the image default (Production); `depends_on` postgres `service_healthy`.
- No change to `Dockerfile`.

### Success Criteria:

#### Automated Verification:

- `docker compose --profile full up -d --build` builds and starts `api`
- `curl -s -o /dev/null -w "%{http_code}" http://127.0.0.1:8080/health` returns `200`
- `curl -s -o /dev/null -w "%{http_code}" http://127.0.0.1:8080/swagger/index.html` returns `404` (Production)
- `docker compose exec api id -u` returns `1654`
- `docker compose run --rm --no-deps -e ConnectionStrings__Rewise= api` exits non-zero with the missing-connection-string message

#### Manual Verification:

- `docker compose logs api` shows a clean start with no connection-string or port warnings

**Implementation Note**: After completing this phase and all automated verification passes, pause here for manual confirmation from the human that the manual testing was successful before proceeding to the next phase.

---

## Phase 4: Integration test project

### Overview

A test project that pins the migration pipeline against a real Postgres 18, and the pattern S-01 will reuse for account-isolation tests (FR-003).

### Changes Required:

#### 1. Keep tests out of the API project and image

**Files**: `rewise.csproj`, `.dockerignore`

**Intent**: The root project globs everything below it; exclude `tests/` entirely so test code, `bin/` and `obj/` never compile or publish into the API.

**Contract**:
- `rewise.csproj`: `<DefaultItemExcludes>$(DefaultItemExcludes);tests/**</DefaultItemExcludes>` with a one-line comment explaining why.
- `.dockerignore`: add `tests/` and `rewise.sln`.

#### 2. Test project

**Files**: `tests/rewise.Tests/rewise.Tests.csproj`, `tests/rewise.Tests/MigrationTests.cs`

**Intent**: One integration test: fresh Postgres 18 container, apply all migrations, assert the baseline is recorded — proving migrations apply to an empty database of the production major version.

**Contract**:
- `net8.0`, `Nullable` enabled, `IsPackable=false`; packages: `Microsoft.NET.Test.Sdk`, `xunit`, `xunit.runner.visualstudio`, `Testcontainers.PostgreSql` (latest versions compatible with `net8.0`); `ProjectReference` to `../../rewise.csproj`.
- Test starts `PostgreSqlBuilder().WithImage("postgres:18")` via `IAsyncLifetime`, builds `RewiseDbContext` with `UseNpgsql(...).UseSnakeCaseNamingConvention()`, calls `MigrateAsync()`, asserts `GetAppliedMigrationsAsync()` contains an id ending in `_InitialBaseline` and `GetPendingMigrationsAsync()` is empty.
- The image tag `postgres:18` is commented as "must match docker-compose.yml".

#### 3. Solution file

**File**: `rewise.sln`

**Intent**: Let Visual Studio open the API and tests together (Test Explorer).

**Contract**: contains `rewise.csproj` and `tests/rewise.Tests/rewise.Tests.csproj`.

### Success Criteria:

#### Automated Verification:

- `dotnet build rewise.sln` finishes with 0 warnings, 0 errors
- `dotnet test rewise.sln` passes (Docker running)
- `dotnet list rewise.sln package --vulnerable --include-transitive` reports no vulnerable packages
- `dotnet publish rewise.csproj -c Release -o <scratch>` output contains no `rewise.Tests*` or xunit assemblies
- `docker build -t rewise-api:local .` still succeeds

#### Manual Verification:

- Visual Studio 2022 opens `rewise.sln`, shows both projects, and Test Explorer runs the test green

**Implementation Note**: After completing this phase and all automated verification passes, pause here for manual confirmation from the human that the manual testing was successful before proceeding to the next phase.

---

## Phase 5: Documentation

### Overview

Record the new commands and conventions where the agent and author will look for them.

### Changes Required:

#### 1. CLAUDE.md

**File**: `CLAUDE.md`

**Intent**: Keep the agent's rules in sync with reality after F-03.

**Contract**:
- `### Commands`: replace "Single project at the repository root … no solution file. Plain `dotnet restore` / `build` / `run` apply" with: API project at root plus `tests/rewise.Tests` and `rewise.sln`; build/test via `dotnet build rewise.sln` / `dotnet test rewise.sln` (bare `dotnet build` hits MSB1011); `dotnet run` and `dotnet ef` still work at the root. Replace the "Local dependencies (planned in F-03)" bullet with the actual flow: copy `.env.example` → `.env`; `docker compose up -d`; `dotnet user-secrets set "ConnectionStrings:Rewise" "Host=localhost;Port=5432;Database=…;Username=…;Password=…"`; `dotnet tool restore`; `dotnet ef database update`; profiles `tools` (pgAdmin) and `full` (API image).
- `### Stack & conventions`: add "Schema names are snake_case via `UseSnakeCaseNamingConvention()`; `EFCore.NamingConventions` moves with the EF Core major version." Update the Npgsql bullet from "swapped at the first database hookup" to "wired in F-03".
- `### Repository state`: add the database layer (empty `RewiseDbContext`, `InitialBaseline`, Compose, test project).

#### 2. Roadmap unknowns

**File**: `context/foundation/roadmap.md`

**Intent**: Close the two F-03 unknowns that planning resolved.

**Contract**: in the F-03 block, mark "Wersja Postgresa" as resolved (Postgres 18, Neon default since 2026-06-05) and "Lokalny `git init`" as resolved (repository already exists). Status fields are managed by the skills, not this edit.

### Success Criteria:

#### Automated Verification:

- `grep -n "rewise.sln" CLAUDE.md` finds the new commands
- `grep -n "snake_case" CLAUDE.md` finds the convention

#### Manual Verification:

- Following only the CLAUDE.md Commands section on a clean clone (after `docker compose down -v`) reaches "Postgres: connected" and a green `dotnet test rewise.sln`

**Implementation Note**: After completing this phase and all automated verification passes, pause here for manual confirmation from the human that the manual testing was successful before proceeding to the next phase.

---

## Testing Strategy

### Unit Tests:

- None — F-03 has no logic to unit-test.

### Integration Tests:

- `MigrationTests`: Testcontainers `postgres:18` → `MigrateAsync()` → baseline applied, nothing pending. Future migrations (S-01 onward) are covered by the same test automatically.

### Manual Testing Steps:

1. `docker compose up -d`, set the user-secret, F5 in VS → "Postgres: connected", `/health` 200.
2. Stop Postgres, F5 → "NOT connected" warning, `/health` still 200.
3. `docker compose --profile full up -d --build` → `http://127.0.0.1:8080/health` 200.
4. `docker compose --profile tools up -d` → pgAdmin connects.
5. Test Explorer in VS runs `MigrationTests` green.

## Performance Considerations

The Development connectivity check has a short timeout so an absent database delays F5 by at most a few seconds. `/health` stays database-free so production probes never wake Neon.

## Migration Notes

`InitialBaseline` is empty; S-01's first real migration stacks on it. The `is_post_add` column rule (CLAUDE.md) is not exercised yet — there is no answers table.

## References

- Roadmap item: `context/foundation/roadmap.md` → F-03
- Platform decisions: `context/foundation/infrastructure.md` → "Aktualizacja 2026-09-28"
- Deploy runbook (on hold): `context/deployment/deploy-plan.md`
- Neon Postgres 18 default: https://neon.com/docs/changelog/2026-06-05
- Current endpoint: `Program.cs:36`; Docker build context: `Dockerfile:9`

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: Compose and env hygiene

#### Automated

- [x] 1.1 `docker compose config` parses without errors — 9342071
- [x] 1.2 `.env` ignored and `.env.example` not ignored by git — 9342071
- [x] 1.3 `docker compose up -d` brings `postgres` to healthy — 9342071
- [x] 1.4 `select version()` reports PostgreSQL 18.x — 9342071

#### Manual

- [x] 1.5 pgAdmin in `tools` profile opens and connects to `postgres` — 9342071
- [x] 1.6 Data survives `docker compose down` + `up -d` — 9342071

### Phase 2: EF Core + Npgsql wiring

#### Automated

- [x] 2.1 `dotnet tool restore` succeeds and `dotnet ef --version` reports 8.0.x — 637230a
- [x] 2.2 `dotnet build rewise.csproj` with 0 warnings, 0 errors — 637230a
- [x] 2.3 No vulnerable packages — 637230a
- [x] 2.4 `dotnet ef database update` applies `InitialBaseline` — 637230a
- [x] 2.5 Second `dotnet ef database update` is a no-op — 637230a
- [x] 2.6 `__EFMigrationsHistory` holds exactly the baseline row — 637230a
- [x] 2.7 No `Migrate(` in `Program.cs` — 637230a

#### Manual

- [x] 2.8 F5 logs "Postgres: connected" and `/health` returns 200 — 0a88173
- [x] 2.9 With Postgres stopped, F5 logs "NOT connected" and `/health` still 200 — 0a88173
- [x] 2.10 Missing user-secret fails startup with a message naming `ConnectionStrings:Rewise` — 0a88173

### Phase 3: `full` profile

#### Automated

- [x] 3.1 `docker compose --profile full up -d --build` starts `api` — 0a88173
- [x] 3.2 `/health` on 127.0.0.1:8080 returns 200 — 0a88173
- [x] 3.3 `/swagger/index.html` returns 404 in the container — 0a88173
- [x] 3.4 Container runs as uid 1654 — 0a88173
- [x] 3.5 Empty `ConnectionStrings__Rewise` makes the container exit with the message — 0a88173

#### Manual

- [x] 3.6 `docker compose logs api` shows a clean start — 0a88173

### Phase 4: Integration test project

#### Automated

- [x] 4.1 `dotnet build rewise.sln` with 0 warnings, 0 errors — 3c131be
- [x] 4.2 `dotnet test rewise.sln` passes — 3c131be
- [x] 4.3 No vulnerable packages across the solution — 3c131be
- [x] 4.4 Published API output contains no test assemblies — 3c131be
- [x] 4.5 `docker build` still succeeds — 3c131be

#### Manual

- [x] 4.6 VS 2022 opens `rewise.sln` and Test Explorer runs the test green — 3c131be

### Phase 5: Documentation

#### Automated

- [x] 5.1 CLAUDE.md contains the `rewise.sln` commands — d690065
- [x] 5.2 CLAUDE.md contains the snake_case convention — d690065

#### Manual

- [x] 5.3 Clean-clone walkthrough of CLAUDE.md Commands reaches "connected" and green tests — d690065
