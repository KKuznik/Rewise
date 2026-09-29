# Frontend Shell (F-02) Implementation Plan

## Overview

Scaffold the Angular frontend in its own directory (`web/`) with its own `package.json`, run it locally with `ng serve`, and have it call the API's `/health` over HTTP through the dev-server proxy. This pays the "two runtimes" cost named in `context/foundation/tech-stack.md` on its own, before S-01 needs sign-up and login screens (roadmap F-02).

## Current State Analysis

- No frontend exists: no directory, no `package.json` (roadmap Baseline, `context/foundation/roadmap.md:69`).
- The API is an ASP.NET Core minimal API whose only endpoint is `/health` (`Program.cs:74`). There is no CORS policy and no `/api` group. In the `http` launch profile it listens on `http://localhost:5084` (`Properties/launchSettings.json:9`).
- `rewise.csproj` sits at the repository root on `Microsoft.NET.Sdk.Web`, so it globs every file below it. `tests/**` is already excluded for exactly that reason (`rewise.csproj:9`).
- `.dockerignore` lists what stays out of the image build context. It knows nothing about a frontend.
- Tooling on the machine: Node 22.12.0 and npm 10.9.0; the global `ng` is 18.2.21. `@angular/cli` latest is 22.2.0 and needs Node `^22.22.3 || ^24.15.0 || >=26`. `@angular/cli@21` (21.2.24) accepts Node `^20.19.0 || ^22.12.0 || >=24`. `angular-eslint` 21.x exists (21.4.0).
- The `ng new` schema in 21.2.24 defaults `testRunner` to `vitest`. It also offers `style: tailwind`, `zoneless`, `ssr` and `aiConfig` as options, and some of them prompt interactively when left unset.

## Desired End State

- `web/` holds an Angular 21 workspace (`rewise-web`): standalone, zoneless, no SSR, plain CSS, and a `package-lock.json` committed.
- With the API running from Visual Studio (`http` profile), `npm start` in `web/` serves `http://localhost:4200`. The page shows one of three states: *checking…*, *API ok*, or *API unreachable*. It fetches the relative path `/health`, and `web/proxy.conf.json` forwards it (and the future `/api/*`) to `http://localhost:5084`.
- `npm test`, `npm run lint` and `npm run build` pass in `web/`.
- The API build, the publish output and the Docker build context contain nothing from `web/`.
- CLAUDE.md documents the frontend commands and the temporary Angular 21 / Node 22.12 decision. The deploy plan records that CORS is needed in F-01.

### Key Discoveries:

- `rewise.csproj:9` excludes `tests/**` from `DefaultItemExcludes`. Without the same entry for `web/**`, the Web SDK treats `web/package.json`, `angular.json` and `tsconfig*.json` as Content, copies them into the publish output and ships them in the public image.
- `Program.cs:74` has no CORS and must stay that way in this change. Relative URLs plus the dev proxy make browser requests same-origin locally.
- `Properties/launchSettings.json:9` gives the proxy target, `http://localhost:5084`.
- The global `ng` (18.2.21) is four majors behind, so scaffolding goes through `npx @angular/cli@21`. After that, every command runs through the workspace's local CLI (`npm run …` / `npx ng …` inside `web/`).
- CLAUDE.md forbids SSR, `UseStaticFiles` serving the Angular build, and a shared DTO project. The boundary is HTTP plus a bearer token.

## What We're NOT Doing

- **CORS in the API.** Static Web Apps and Container Apps will be different origins, so a CORS policy (origin from configuration) arrives with F-01. Phase 3 records this in `deploy-plan.md`.
- **Auth, bearer-token interceptor, login screens.** All S-01. No HTTP interceptor skeleton now.
- **Angular 22 / Node upgrade.** Decided against for now. Angular 22 requires Node ≥ 22.22.3, and the upgrade is a later `ng update` once Node is updated.
- **Tailwind or any design system.** Plain CSS. The design system is decided when real views exist (`/10x-ui`).
- **SSR, a Compose service for the frontend, Static Web Apps hosting, e2e tests.** None of them is needed to prove the HTTP boundary locally.
- **Generated AI config (`--ai-config`).** Set to `none`: a `web/CLAUDE.md` from the Angular template would compete with the root CLAUDE.md (for example, generic SSR advice).
- **Changing the API's behaviour.** Only the build/publish exclusion in `rewise.csproj` changes.

## Implementation Approach

Scaffold with the official CLI in one fully-flagged, non-interactive command, then immediately fence the new directory off from the .NET project and the Docker build. Only then add the single piece of real code: a health call through the proxy, with its unit test and lint. Documentation goes last, when the commands it describes are verified.

## Critical Implementation Details

- **`--skip-git` is mandatory.** The repository already exists at the root, and without the flag `ng new` would run `git init` inside `web/` and create a nested repository.
- **Pass every prompting option explicitly** (`--style`, `--ssr`, `--zoneless`, `--routing`, `--ai-config`), together with `--interactive=false`, so the command never stops on a prompt.
- **`ng test` with Vitest watches by default** in a terminal. Automated criteria use `npm test -- --watch=false`.

## Phase 1: Scaffold `web/` and isolate it from the API

### Overview

Create the Angular 21 workspace with the official CLI and make sure the .NET build, publish and Docker context ignore it.

### Changes Required:

#### 1. Angular workspace

**File**: `web/` (new, generated)

**Intent**: Create the frontend with the official CLI, pinned to major 21 because of the machine's Node 22.12.0, with every option fixed by the decisions above.

**Contract**: Run from the repository root:

```
npx -y @angular/cli@21 new rewise-web --directory=web --style=css --ssr=false --zoneless --routing --test-runner=vitest --package-manager=npm --ai-config=none --skip-git --interactive=false
```

The generated `web/.gitignore` (covering `node_modules/`, `dist/`, `.angular/`) and `web/package-lock.json` are kept and committed. There's no nested `.git` in `web/`.

#### 2. Keep `web/` out of the API project

**File**: `rewise.csproj`

**Intent**: The root Web SDK project must not pick up frontend JSON/config files as Content, or walk `node_modules`.

**Contract**: `DefaultItemExcludes` gains `web/**` next to `tests/**`, with the existing comment extended to name both.

#### 3. Keep `web/` out of the image

**File**: `.dockerignore`

**Intent**: The API image build context must not upload the frontend (including `node_modules`).

**Contract**: A `web/` entry is added.

### Success Criteria:

#### Automated Verification:

- Workspace builds: `npm run build` in `web/`
- Generated tests pass: `npm test -- --watch=false` in `web/`
- No nested repository: `web/.git` does not exist, and `git status` shows `web/` as untracked files of the root repo without `node_modules/`
- Solution still builds with 0 warnings: `dotnet build rewise.sln`
- Publish output carries no frontend files: `dotnet publish rewise.csproj -c Release -o <scratch>` contains no `package.json`, `angular.json` or `tsconfig*.json`
- Solution tests still pass: `dotnet test rewise.sln` (Docker running)

#### Manual Verification:

- Visual Studio 2022 opens `rewise.sln` and shows no `web/` files under the `rewise` project

**Implementation Note**: After completing this phase and all automated verification passes, pause here for manual confirmation from the human that the manual testing was successful before proceeding to the next phase.

---

## Phase 2: Health through the proxy, plus quality

### Overview

Wire HTTP, call `/health` through the dev-server proxy, show the result, and add the unit test and ESLint that later slices rely on.

### Changes Required:

#### 1. Dev-server proxy

**File**: `web/proxy.conf.json` (new), `web/angular.json`

**Intent**: Browser requests stay same-origin (`localhost:4200`), and the dev server forwards API paths to the API, so no CORS is needed locally.

**Contract**: The proxy forwards `/health` and `/api` to `http://localhost:5084` (`secure: false`, since plain HTTP). `angular.json` → `projects.rewise-web.architect.serve.options.proxyConfig: "proxy.conf.json"`.

#### 2. HTTP client

**File**: `web/src/app/app.config.ts`

**Intent**: Make `HttpClient` available application-wide.

**Contract**: `provideHttpClient(withFetch())` is added to the providers.

#### 3. Health service

**File**: `web/src/app/health/` (generated with `npx ng g service health/health`; keep the CLI's file and class naming)

**Intent**: A single place that asks the API whether it is alive and turns the answer into a state the UI can show. It never throws to the caller.

**Contract**: The service exposes a method returning an observable of `'ok' | 'unreachable'`. It calls the relative URL `/health`: HTTP 200 with body `status === "ok"` gives `'ok'`, and any HTTP error, network failure or other body gives `'unreachable'`. No base URL or `environment.ts` is involved; the path stays relative.

#### 4. Shell screen

**File**: `web/src/app/app.ts`, `app.html`, `app.css` (names as generated)

**Intent**: Replace the CLI placeholder page with a minimal shell that shows the API state. It keeps `<router-outlet>` for S-01.

**Contract**: The component holds a signal with state `'checking' | 'ok' | 'unreachable'`, starts at `'checking'`, and asks the health service once on init. The three states render distinct text: "Checking API…", "API ok", "API unreachable". The generated `app.spec.ts` is updated to match the new template.

#### 5. Unit test

**File**: the health service spec (next to the service)

**Intent**: Establish the HTTP-mocking pattern that S-01 will reuse.

**Contract**: The test uses `provideHttpClient()` + `provideHttpClientTesting()` with `HttpTestingController`. It covers three cases: 200 `{status:"ok"}` → `'ok'`; HTTP 500/504 → `'unreachable'`; a network error → `'unreachable'`. It also asserts the request goes to `/health` (relative) and that none are outstanding.

#### 6. ESLint

**File**: `web/` (via schematic)

**Intent**: A static guard against drift from Angular practice (the author's self-assessment says `can_judge_agent: false`).

**Contract**: Run `npx ng add angular-eslint@21 --skip-confirmation` inside `web/`. `npm run lint` runs `ng lint` with the schematic's defaults, and there's no custom rule tuning.

### Success Criteria:

#### Automated Verification:

- Unit tests pass, including the health service spec: `npm test -- --watch=false` in `web/`
- Lint passes: `npm run lint` in `web/`
- Production build passes: `npm run build` in `web/`
- No high or critical advisories in runtime dependencies: `npm audit --omit=dev --audit-level=high` in `web/`
- API untouched apart from the exclusion: `git diff --stat` shows no change to `Program.cs`

#### Manual Verification:

- With the API running from VS (`http` profile) and `npm start` in `web/`, `http://localhost:4200` shows "API ok", and the browser's network tab shows `/health` requested from `localhost:4200` (same origin, no CORS error)
- With the API stopped, reloading shows "API unreachable" (not a blank page or an unhandled error in the console)
- While the request is pending (for example, with network throttling), "Checking API…" is visible

**Implementation Note**: After completing this phase and all automated verification passes, pause here for manual confirmation from the human that the manual testing was successful before proceeding to the next phase.

---

## Phase 3: Documentation

### Overview

Make the frontend discoverable to the next agent and record the decisions that expire later.

### Changes Required:

#### 1. CLAUDE.md

**File**: `CLAUDE.md`

**Intent**: The next session must know how to run, test and lint the frontend, and why it is on Angular 21.

**Contract**: The changes touch three sections:
- **Stack & conventions** gets a bullet: the frontend is Angular 21 in `web/` (temporary, because Node 22.12.0 on the machine and Angular 22 needs Node ≥ 22.22.3). Update Node, then `ng update` to 22. Don't use the global `ng` (18). Local calls go through `web/proxy.conf.json` with relative URLs, and there's no CORS until F-01.
- **Commands** gets the frontend: `cd web`, `npm install`, `npm start` (needs the API on `:5084`), `npm test -- --watch=false`, `npm run lint` and `npm run build`. Mention that `web/**` is excluded from `rewise.csproj` and `.dockerignore`, and why.
- **Repository state** notes that the frontend shell exists.

#### 2. Deploy plan

**File**: `context/deployment/deploy-plan.md`

**Intent**: F-01 must not rediscover that the production frontend and the API are different origins.

**Contract**: One bullet in the top banner (in Polish, matching the file): a CORS policy in the API with the Static Web Apps origin from configuration becomes a requirement of F-01, because locally the proxy from `web/proxy.conf.json` hides it.

### Success Criteria:

#### Automated Verification:

- CLAUDE.md mentions `web/`, `npm start` and `proxy.conf.json`: `grep` finds each
- `deploy-plan.md` mentions CORS: `grep -n CORS context/deployment/deploy-plan.md`

#### Manual Verification:

- Following only the CLAUDE.md Commands section from a fresh terminal gets the shell to "API ok"

---

## Testing Strategy

### Unit Tests:

- Health service: ok body, HTTP error, network error, relative URL, no outstanding requests.
- App component (generated spec, adjusted): it renders and starts in the "Checking API…" state.

### Integration Tests:

- None added. The .NET integration suite (`dotnet test rewise.sln`) must still pass unchanged.

### Manual Testing Steps:

1. Start Postgres (`docker compose up -d`) and the API from VS (`http` profile).
2. `cd web && npm start`, then open `http://localhost:4200`. It shows "API ok".
3. Stop the API and reload. It shows "API unreachable".
4. `dotnet publish` output and `docker build .` context contain nothing from `web/`.

## Performance Considerations

None. One request per page load.

## Migration Notes

None. No schema or data change.

## References

- Roadmap item: `context/foundation/roadmap.md` (F-02)
- Stack rationale: `context/foundation/tech-stack.md`
- Existing exclusion precedent: `rewise.csproj:9`
- API port: `Properties/launchSettings.json:9`
- Prior plan style: `context/archive/2026-09-29-local-dev-environment/plan.md`

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: Scaffold `web/` and isolate it from the API

#### Automated

- [x] 1.1 Workspace builds: `npm run build` in `web/` — e7f8f6f
- [x] 1.2 Generated tests pass: `npm test -- --watch=false` in `web/` — e7f8f6f
- [x] 1.3 No nested repository: `web/.git` does not exist, and `git status` shows `web/` as untracked files of the root repo without `node_modules/` — e7f8f6f
- [x] 1.4 Solution still builds with 0 warnings: `dotnet build rewise.sln` — e7f8f6f
- [x] 1.5 Publish output carries no frontend files: `dotnet publish rewise.csproj -c Release -o <scratch>` contains no `package.json`, `angular.json` or `tsconfig*.json` — e7f8f6f
- [x] 1.6 Solution tests still pass: `dotnet test rewise.sln` (Docker running) — e7f8f6f

#### Manual

- [x] 1.7 Visual Studio 2022 opens `rewise.sln` and shows no `web/` files under the `rewise` project — e7f8f6f

### Phase 2: Health through the proxy, plus quality

#### Automated

- [x] 2.1 Unit tests pass, including the health service spec: `npm test -- --watch=false` in `web/` — 1358c5e
- [x] 2.2 Lint passes: `npm run lint` in `web/` — 1358c5e
- [x] 2.3 Production build passes: `npm run build` in `web/` — 1358c5e
- [x] 2.4 No high or critical advisories in runtime dependencies: `npm audit --omit=dev --audit-level=high` in `web/` — 1358c5e
- [x] 2.5 API untouched apart from the exclusion: `git diff --stat` shows no change to `Program.cs` — 1358c5e

#### Manual

- [x] 2.6 With the API running from VS (`http` profile) and `npm start` in `web/`, `http://localhost:4200` shows "API ok", and the browser's network tab shows `/health` requested from `localhost:4200` (same origin, no CORS error) — 1358c5e
- [x] 2.7 With the API stopped, reloading shows "API unreachable" (not a blank page or an unhandled error in the console) — 1358c5e
- [x] 2.8 While the request is pending (for example, with network throttling), "Checking API…" is visible — 1358c5e

### Phase 3: Documentation

#### Automated

- [x] 3.1 CLAUDE.md mentions `web/`, `npm start` and `proxy.conf.json`: `grep` finds each — 7400920
- [x] 3.2 `deploy-plan.md` mentions CORS: `grep -n CORS context/deployment/deploy-plan.md` — 7400920

#### Manual

- [x] 3.3 Following only the CLAUDE.md Commands section from a fresh terminal gets the shell to "API ok" — 7400920
