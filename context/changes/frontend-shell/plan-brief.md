# Frontend Shell (F-02) — Plan Brief

> Full plan: `context/changes/frontend-shell/plan.md`

## What & Why

An Angular frontend in its own directory (`web/`), with its own `package.json`, runs locally and calls the API's `/health` over HTTP. This pays the "two runtimes" cost from `tech-stack.md` separately, so S-01 (accounts, login) can start on a working HTTP boundary instead of building it alongside auth.

## Starting Point

No frontend exists. The API is a minimal API with one endpoint, `/health`, on `http://localhost:5084` (`http` profile), and has no CORS. The root `rewise.csproj` (Web SDK) globs everything below it and excludes only `tests/**`. The machine has Node 22.12.0 and an outdated global `ng` 18.

## Desired End State

`npm start` in `web/` serves `localhost:4200`, which shows "Checking API…", then "API ok" or "API unreachable". The request is a relative `/health`, forwarded to the API by the dev-server proxy. `npm test`, `npm run lint` and `npm run build` pass. Nothing from `web/` ends up in the API build, publish output or Docker image.

## Key Decisions Made

| Decision | Choice | Why (1 sentence) |
| --- | --- | --- |
| Angular version | Angular 21 via `npx @angular/cli@21`, Node unchanged | Angular 22 needs Node ≥ 22.22.3; the author chose not to change the machine now, and `ng update` to 22 comes later |
| Local API connection | `ng serve` proxy (`/health`, `/api` → `:5084`), relative URLs | No API change and no CORS locally; CORS is recorded as an F-01 requirement |
| Directory | `web/` (project `rewise-web`) | Short, technology-neutral, pairs with `rewise-api` |
| Quality baseline | CLI default Vitest + health service test + `angular-eslint` | `npm test` / `npm run lint` become automated criteria for every later slice |
| Styling | Plain CSS | The design system is decided when real views exist |
| AI config from `ng new` | `none` | A generated `web/CLAUDE.md` would compete with the root CLAUDE.md |
| Isolation from .NET | `web/**` in `DefaultItemExcludes`, `web/` in `.dockerignore` | Otherwise the Web SDK ships `package.json` / `angular.json` in the public image |

## Scope

**In scope:**
- `ng new` (standalone, zoneless, no SSR, routing, `--skip-git`)
- Exclusions in `rewise.csproj` and `.dockerignore`
- Proxy config, `provideHttpClient(withFetch())`, health service and a three-state shell screen
- Health service unit test, ESLint
- CLAUDE.md (stack, commands, state) and a CORS note in `deploy-plan.md`

**Out of scope:**
- CORS in the API, auth/interceptor/login screens (S-01), Angular 22 / Node upgrade
- Tailwind or a design system, SSR, a Compose service for the frontend, Static Web Apps hosting, e2e tests

## Architecture / Approach

Browser → `localhost:4200` (`ng serve`) → proxy forwards `/health` and `/api/*` → API on `localhost:5084`. Locally everything is same-origin, and the frontend never knows the API's address. In production (F-01) the frontend moves to Static Web Apps as a different origin, which is when CORS is added.

## Phases at a Glance

| Phase | What it delivers | Key risk |
| --- | --- | --- |
| 1. Scaffold `web/` and isolate it | Angular 21 workspace; .NET build, publish and Docker context ignore it | Nested git repo or interactive prompt if a flag is missed |
| 2. Health through the proxy, plus quality | Three-state screen, health service test, ESLint | Proxy misconfigured, so it looks like "unreachable" even with the API up |
| 3. Documentation | CLAUDE.md commands and decisions; CORS note for F-01 | Docs drift from the verified commands |

**Prerequisites:** Node 22.12.0 and npm (present); npm registry access for `npx`; for manual checks, the API running from VS (which needs Postgres in Compose).
**Estimated effort:** ~1 session across 3 small phases.

## Open Risks & Assumptions

- Angular 21 is one major behind from day one. The upgrade depends on updating Node on the company computer.
- The proxy hides the cross-origin reality of production. If the CORS note is missed, F-01 breaks at the first browser call.
- Assumes `angular-eslint@21` stays compatible with CLI 21.2.x (21.4.0 is published).

## Success Criteria (Summary)

- With the API up, the author opens `localhost:4200` and sees "API ok". With the API down, it shows "API unreachable", with no console errors.
- `npm test`, `npm run lint`, `npm run build`, `dotnet build rewise.sln` and `dotnet test rewise.sln` all pass.
- The API publish output and image contain nothing from `web/`.
