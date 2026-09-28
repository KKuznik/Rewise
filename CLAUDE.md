# CLAUDE.md

## Project rules — rewise

### Hard rules

- **Tenancy is a barrier, not a filter.** Every query touching articles, questions, answers or results is scoped by the owning account (FR-003 + PRD guardrail: "żadne konto nie widzi artykułów, pytań ani wyników innego konta"). Registration is open, so an unscoped query is a data leak, not a bug. No endpoint returns a row the caller does not own.
- **A failed generation never destroys saved content.** Persist the pasted article before calling the model; an LLM failure on FR-007 must leave the already-saved article intact. PRD guardrail.
- **Post-add test answers do not feed question selection.** FR-008: the test taken immediately after adding an article measures short-term memory. The answers table carries `is_post_add boolean not null`, set at write time; every query feeding FR-011 filters `where is_post_add = false`. A migration that adds or alters the answers table without that column does not pass review — the distinction cannot be reconstructed later. (Column name assumed; confirm it at the first migration.)
- **Migrations run before the traffic shift, never at startup.** A Container Apps rollback restores the previous image; it does not revert the schema. `Program.cs` never calls `Database.Migrate()` — migrations are their own step (`dotnet ef database update`, or a migration Job) that must succeed before `az containerapp ingress traffic set` points at the new revision. This is what makes the `is_post_add` rule above enforceable: roll the image back after a bad migration and the column is still there, holding values no later query can re-derive.
- **Never write to `context/archive/`.** Archived changes are immutable; if a resolved target path starts with `context/archive/`, abort with: "This change is archived. Open a new change with `/10x-new` instead."
- **Destructive actions are human-only.** Drop a database, rotate a primary secret, delete a resource group — panel-by-hand operations, even when the agent suggests them. Manual click costs 30 seconds; cleanup after an automated mistake costs hours.
- **Local-only until the final phase.** The author works on a company computer: no `git push`, no `docker push`, no `az` command that creates or changes a remote resource, no Neon project — until the author explicitly lifts this. Everything runs locally; dependencies (Postgres) run in Docker Compose. A local `git init` without a remote is fine.
- **Tokens are scoped, not master keys.** Deployment target (final phase) is Azure Container Apps (Consumption) in `westeurope` — Angular on Static Web Apps Free — on the author's **existing** Azure subscription (no new account, so no 12-month welcome offer). Postgres is **Neon Free**, not Azure Flexible Server. The agent's Azure credential is a service principal with Contributor limited to the project's resource group — never Owner, never at subscription level. In CI it is a federated OIDC credential (`azure/login@v2`), so no long-lived Azure secret is ever stored; the `subject` match is case-sensitive. The agent may create revisions and shift traffic between existing ones; it may not create or delete the resource group, the Neon project or branch, or any role assignment.
- **Images go to GHCR, never ACR.** `az containerapp up --source .` quietly creates an Azure Container Registry (Basic ~$5/mc), which is the one thing that breaks the $0 cost model — build locally and deploy with `--image ghcr.io/<user>/rewise-api:<tag>`. The package is public, so the image carries the compiled app and nothing else: the connection string and the FR-007 model key are Container Apps secrets, never layers. A first push lands **private** — flip the package to Public before deploying, or the anonymous pull fails and the revision never starts. Pushing needs a classic PAT with `write:packages`; fine-grained tokens do not cover Packages. Cost reasoning: @context/foundation/infrastructure.md.
- **Tokens live in env vars**, never in a committed `.mcp.json` and never in plaintext in conversation. The model key for FR-007 is read from configuration, not hardcoded. Locally it is a real key in `dotnet user-secrets` (stored under `%APPDATA%\Microsoft\UserSecrets\`, outside the repo); the local Postgres connection string goes there too. The Compose password lives in an uncommitted `.env`.

### Stack & conventions

- **Target framework is .NET 8 (temporary, author's decision 2026-09-28).** The author develops in Visual Studio 2022, which does not officially support .NET 10. .NET 8 support ends **2026-11-10** — before the MVP is likely done — so return to `net10.0` when VS 2026 is available and before the first deploy. Do not go below `net8.0`, and do not use .NET 9+ APIs in the meantime (e.g. `AddOpenApi`/`MapOpenApi`, `ForwardedHeadersOptions.KnownIPNetworks`). OpenAPI in Development comes from Swashbuckle (`/swagger`), as in the .NET 8 `webapi` template.
- **Backend is the leading skeleton.** ASP.NET Core minimal API (`rewise.csproj`, `Program.cs`). Account isolation (FR-003), the model call (FR-007) and question selection from answer history (FR-011) all live here, not in the client.
- **Do not add `!` to silence a nullable warning** — narrow the type or check it. Enabled properties: @rewise.csproj.
- **Postgres via Npgsql.** The starter's default EF Core provider is swapped for Npgsql at the first database hookup; do not scaffold against SQL Server.
- **The Angular boundary is HTTP plus a bearer token, nothing else.** The frontend keeps its own directory and its own `package.json`. No shared DTO project, no server-side rendering of Angular from ASP.NET, no `UseStaticFiles` serving the Angular build. Two runtimes are the accepted cost of this stack — do not pay it down by merging them.
- **Delete the `/weatherforecast` sample at the first real endpoint**, together with the `WeatherForecast` record. New endpoints do not copy its shape: they register in `app.MapGroup("/api").RequireAuthorization()`, whose filter supplies the caller's account id. No top-level `app.MapGet` except `/health`. (Group path and the health exception are assumed; confirm at the first real endpoint.)

### Commands

Single project at the repository root — `rewise.csproj` sits next to `Program.cs`, no solution file. Plain `dotnet restore` / `build` / `run` apply; launch profiles and ports are in @Properties/launchSettings.json. `rewise.http` drives the running API from an editor's REST client.

- **On `NETSDK1045`, install the SDK the project targets** — never lower `TargetFramework` below the decision recorded under Stack & conventions to match whatever SDK the machine happens to have.
- **Local dependencies** (planned in F-03 `local-dev-environment`): `docker compose up -d` starts Postgres; the API runs from Visual Studio (F5, `http` profile); schema changes go through `dotnet ef database update` against the local database — never `Database.Migrate()` at startup, so the local flow matches the deploy flow.

### Repository state

Backend skeleton plus a deploy path; nothing else is wired. **Local-only phase**: the app is containerised and verified locally but **not deployed**, and deployment is deliberately the last step of milestone M-1 (roadmap F-01). The code targets `net8.0` (`Dockerfile` on `sdk:8.0` → `aspnet:8.0`, switched 2026-09-28 and verified: build with 0 warnings, no vulnerable packages, `/health` 200 locally and in the container). It serves plain HTTP on 8080, and `/health` is the only endpoint. The Azure side of @context/deployment/deploy-plan.md is on hold. What the scaffold actually generated, versus what was merely recorded as intent for a later step, is in @context/changes/bootstrap-verification/verification.md — read it before assuming a component exists. Run `git status` before reaching for git: the project was not a repository at scaffold time.

### Operating rules

- **Stay on CLI for live infra.** Add an MCP server only after one session spends 3+ turns on `--help` for the same tool.
- **Watch the anti-bias cross-check for rot.** If five consecutive `/10x-infra-research` runs end in "proceed with the leader", revise the criteria in `@.claude/skills/10x-infra-research/references/agent-friendly-criteria.md`.

### Contracts

- @context/foundation/prd.md — scope, FR ids, guardrails
- @context/foundation/tech-stack.md — stack and starter. Its `deployment_target: azure-app-service` hint was the registry card's first default, not a decision; infrastructure.md supersedes it.
- @context/foundation/README.md · @context/changes/README.md · @context/archive/README.md — the convention for each `context/` tier, stated at the source
- @context/foundation/infrastructure.md — platform decision (see its 2026-09-28 update: Neon, existing subscription, .NET 8), cost model, operational story (preview/secrets/rollback/approval/logs), risk register
- @context/deployment/deploy-plan.md — deploy runbook for `rewise-api` (on hold until the final phase): what already shipped into the image, the human-only Azure prerequisites, the verification sweep and the rollback command
