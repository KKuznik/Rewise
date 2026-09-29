# Account registration and login (S-01) Implementation Plan

## Overview

Implement roadmap slice S-01 (FR-001, FR-002, FR-003). A user registers with email and password, logs in, logs out, and after logging in sees their (empty) library. This change adds the first real schema (Identity accounts), the bearer-token authentication scheme and the `/api` group with `RequireAuthorization()`. It also builds the FR-003 isolation barrier as a mechanism in `RewiseDbContext`: every account-owned query is filtered by the caller's account, and every account-owned insert is stamped with it. On the Angular side it adds the login, register and library screens, a token interceptor with refresh, and a route guard.

## Current State Analysis

- The API has a single top-level endpoint, `/health` (`Program.cs:74`). There is no authentication scheme, no `/api` group and no `app.UseAuthentication()` / `UseAuthorization()`.
- `RewiseDbContext` is empty (`Data/RewiseDbContext.cs:6`). There is one empty migration, `InitialBaseline` (`Migrations/20260929093629_InitialBaseline.cs`).
- EF Core 8 runs on Npgsql with `UseSnakeCaseNamingConvention()` (`Program.cs:34-35`). The app fails at startup without `ConnectionStrings:Rewise` (`Program.cs:25-32`).
- `UseForwardedHeaders` is already configured (`Program.cs:15-22`), and `.NET Data Protection` is auto-configured on Container Apps (infrastructure.md). Bearer tokens are protected by Data Protection.
- Tests: `tests/rewise.Tests` has `PostgresFixture` (Testcontainers `postgres:18`, `CreateContext()`) and `MigrationTests`. `Model_has_no_changes_missing_a_migration` fails on any model change that has no migration (`tests/rewise.Tests/MigrationTests.cs:28`). The test project has no `WebApplicationFactory` yet.
- Frontend: `web/src/app/app.routes.ts` is empty. `app.config.ts` provides `provideHttpClient(withFetch())` without interceptors. `App` shows the health state (`app.ts`, `app.html`). `Health` in `web/src/app/health/health.ts` is the service + spec pattern to follow. The frontend-shell plan explicitly left auth, the interceptor and login screens to S-01 (`context/archive/2026-09-29-frontend-shell/plan.md:35`).
- Local calls go through `web/proxy.conf.json` (`/api` → `http://localhost:5084`). There is no CORS until F-01.

## Desired End State

- `POST /api/auth/register`, `POST /api/auth/login`, `POST /api/auth/refresh` (anonymous) and `POST /api/auth/logout` (authenticated) exist. Login and refresh return the .NET 8 `AccessTokenResponse` (`tokenType`, `accessToken`, `expiresIn`, `refreshToken`).
- Every other route under `/api` requires a bearer token. The group's endpoint filter resolves the caller's account id into a scoped `ICurrentAccount`.
- `RewiseDbContext` applies a global query filter to every entity that implements `IAccountOwned`. With no current account the filter matches nothing (fail closed). `SaveChanges` stamps `AccountId` on added owned entities and rejects writes that lack an account or change an entity's owner.
- `GET /api/me` returns the caller's `{ email }`.
- Angular has these routes: `/login`, `/register`, and `/`, which shows the library, is guarded and has an empty state plus a logout button. Tokens persist in `localStorage`. The interceptor adds `Authorization: Bearer`, and on a 401 it refreshes once (single-flight) and retries; if the refresh fails, it clears the tokens and navigates to `/login`.
- How to verify: `dotnet test rewise.sln` passes, including the auth and isolation integration tests. `npm test -- --watch=false`, `npm run lint` and `npm run build` pass in `web/`. A manual browser walkthrough of register → library → logout → login succeeds.

### Key Discoveries:

- In .NET 8, `IdentityConstants.BearerScheme` + `AddBearerToken` + `SignInManager` form the pipeline that `MapIdentityApi` uses internally. With it we can write three thin endpoints without taking on the dozen unused endpoints (forgotPassword, 2FA, manage) and without any .NET 9+ API.
- The `CLAUDE.md` rule "No top-level `app.MapGet` except `/health`" and the `/api` group contract. The auth endpoints live in an `AllowAnonymous()` subgroup of that group, and the group's account filter must skip anonymous endpoints.
- `deploy-plan.md` notes that `RequireAuthorization()` without a registered scheme crashes the app at runtime, so this change must register the scheme when it creates the group.
- EF Core 8 has no `HasPendingModelChanges()`. The existing snapshot-diff test already covers that gap.

## What We're NOT Doing

- No email confirmation, forgot/reset password, 2FA, account management endpoints or email sender (the local-only phase allows no remote email service).
- No roles and no admin (flat model in the PRD). We use `IdentityUserContext`, not `IdentityDbContext`, so the schema has no role tables.
- No rate limiting on the auth endpoints and no per-account limits. The per-account daily article/generation limit is decided in S-02, where the model cost arises.
- No articles table and no `/api/articles` endpoint. That is S-02. The library screen is an empty state.
- No Postgres row-level security.
- No CORS policy or API base-URL configuration (F-01).
- No external identity provider.
- No per-request security-stamp validation of access tokens: after logout, an access token stays valid until it expires (1 h).
- No persistent Data Protection key ring for the Compose `full` profile. A container restart invalidates tokens there, which is acceptable locally.

## Implementation Approach

We build from the inside out: first the schema (Phase 1), then the authentication endpoints on top of it (Phase 2), then the account-scoping barrier that every later slice relies on (Phase 3), and finally the Angular screens that consume it (Phase 4). Each API phase is proven by Testcontainers-backed integration tests before the next phase starts. The barrier is tested with a test-only owned entity, so FR-003 is proven before any real owned data exists.

## Critical Implementation Details

- **Integration-test configuration timing.** `Program.cs` reads `ConnectionStrings:Rewise` before `builder.Build()`. With minimal hosting, `WebApplicationFactory.ConfigureAppConfiguration` sources arrive too late for that read. Supply the Testcontainers connection string through `builder.UseSetting("ConnectionStrings:Rewise", …)` in `ConfigureWebHost`, or through an environment variable set before the factory is created. Apply migrations from the test fixture (`MigrateAsync`), never from the app.
- **Refresh must validate the security stamp.** Logout revokes refresh tokens by rotating the security stamp (`UserManager.UpdateSecurityStampAsync`). The refresh endpoint must call `SignInManager.ValidateSecurityStampAsync` on the unprotected refresh ticket, otherwise logout revokes nothing.
- **The global query filter must reference a DbContext member,** not a captured local or a value read in `OnModelCreating`. EF caches the model, so only a context property is re-evaluated per query.

## Phase 1: Identity schema

### Overview

Add the `Account` entity and the Identity EF stores to `RewiseDbContext`, configure the password and lockout policy, and create the first real migration.

### Changes Required:

#### 1. Package

**File**: `rewise.csproj`

**Intent**: Bring in the ASP.NET Core Identity EF Core stores on the same 8.0 line as EF Core.

**Contract**: `Microsoft.AspNetCore.Identity.EntityFrameworkCore` at the latest 8.0.x patch compatible with EF Core 8.0.31. `dotnet list package --vulnerable --include-transitive` stays clean.

#### 2. Account entity and context

**File**: `Data/Account.cs` (new), `Data/RewiseDbContext.cs`

**Intent**: The account is the owner of all future data. The context becomes an Identity user context without roles.

**Contract**: `public sealed class Account : IdentityUser<Guid>`. `RewiseDbContext : IdentityUserContext<Account, Guid>`. Update the comment on the context. Identity tables get snake_case names from the existing convention (e.g. `asp_net_users`). Leave table names at the convention's output; don't rename them by hand.

#### 3. Identity registration and policy

**File**: `Program.cs`

**Intent**: Register the Identity core services with the agreed policy. No UI, no cookies, no roles.

**Contract**: `AddIdentityCore<Account>(…)` + `AddEntityFrameworkStores<RewiseDbContext>()` + `AddSignInManager()`. Options:
- `User.RequireUniqueEmail = true`.
- `SignIn.RequireConfirmedAccount = false` and `SignIn.RequireConfirmedEmail = false`.
- `Password.RequiredLength = 12`, with `RequireDigit`, `RequireLowercase`, `RequireUppercase` and `RequireNonAlphanumeric` all `false` and `RequiredUniqueChars = 1`.
- `Lockout.MaxFailedAccessAttempts = 5`, `Lockout.DefaultLockoutTimeSpan = 5 min` and `Lockout.AllowedForNewUsers = true`.

The email is also the `UserName`.

#### 4. Migration

**File**: `Migrations/<timestamp>_AddAccounts.cs` (+ Designer, updated snapshot)

**Intent**: Create the Identity user tables (users, user claims, user logins, user tokens). Create it with `dotnet ef migrations add AddAccounts`, never by hand.

**Contract**: The migration contains only Identity user tables and no role tables. It applies after `InitialBaseline`.

#### 5. Test fixture follows the new context

**File**: `tests/rewise.Tests/MigrationTests.cs`

**Intent**: Keep the migration tests meaningful after the context changes.

**Contract**: `Migrations_apply_to_an_empty_database` also asserts that `_AddAccounts` is applied.

### Success Criteria:

#### Automated Verification:

- Solution builds with 0 warnings: `dotnet build rewise.sln`
- Migration tests pass (both applied, no model drift): `dotnet test rewise.sln`
- No vulnerable packages: `dotnet list rewise.csproj package --vulnerable --include-transitive`

#### Manual Verification:

- `dotnet ef database update` against the Compose Postgres creates `asp_net_users` and the other user tables, with no role tables (checked in pgAdmin or `psql`)

**Implementation Note**: After completing this phase and all automated verification passes, pause here for manual confirmation from the human that the manual testing was successful before proceeding to the next phase.

---

## Phase 2: Auth endpoints

### Overview

Register the bearer scheme, create the `/api` group and implement register, login, refresh and logout. Prove the full cycle with integration tests against a real Postgres.

### Changes Required:

#### 1. Authentication and authorization pipeline

**File**: `Program.cs`

**Intent**: The bearer scheme is the only scheme; authorization is available to the `/api` group.

**Contract**: `AddAuthentication(IdentityConstants.BearerScheme).AddBearerToken(IdentityConstants.BearerScheme)` with the default lifetimes (access 1 h, refresh 14 days). `AddAuthorization()`. `app.UseAuthentication(); app.UseAuthorization();` come after `UseForwardedHeaders()` and before the endpoints. `/health` stays top-level and anonymous. Make `Program` visible to tests (`public partial class Program;`).

#### 2. The `/api` group and the auth endpoints

**File**: `Api/AuthEndpoints.cs` (new), `Program.cs`

**Intent**: The thin Identity endpoints, the only anonymous routes under `/api`.

**Contract**: `var api = app.MapGroup("/api").RequireAuthorization();` then `api.MapGroup("/auth").AllowAnonymous()` with:
- `POST /api/auth/register` — body `{ email, password }`. Creates the `Account` (UserName = Email). Returns `200` with an empty body. On validation or Identity errors it returns `400 ValidationProblem`, with the Identity error codes (e.g. `DuplicateUserName`, `PasswordTooShort`) as keys. The client does not auto-login; the frontend logs in after a successful register.
- `POST /api/auth/login` — body `{ email, password }`. Sets `signInManager.AuthenticationScheme = IdentityConstants.BearerScheme` and calls `PasswordSignInAsync(email, password, isPersistent: false, lockoutOnFailure: true)`. On success the bearer handler writes the `AccessTokenResponse`. On any failure (wrong password, unknown email, locked out) it returns `401 Problem` with the same generic detail.
- `POST /api/auth/refresh` — body `{ refreshToken }`. Returns 401 on an invalid or expired ticket or a stale security stamp, and a new `AccessTokenResponse` otherwise.
- `POST /api/auth/logout` — `.RequireAuthorization()` explicitly (it overrides the subgroup's `AllowAnonymous`). Rotates the caller's security stamp and returns `204`.

The refresh contract follows the pattern of .NET 8's `IdentityApiEndpointRouteBuilderExtensions`:

```csharp
var ticket = bearerOptions.Get(IdentityConstants.BearerScheme).RefreshTokenProtector.Unprotect(req.RefreshToken);
if (ticket?.Properties.ExpiresUtc is not { } exp || time.GetUtcNow() >= exp ||
    await signInManager.ValidateSecurityStampAsync(ticket.Principal) is not { } user)
    return TypedResults.Challenge();
var principal = await signInManager.CreateUserPrincipalAsync(user);
return TypedResults.SignIn(principal, authenticationScheme: IdentityConstants.BearerScheme);
```

(`bearerOptions` is `IOptionsMonitor<BearerTokenOptions>`, `time` is `TimeProvider`.) Login and refresh return through the bearer sign-in, so their response shape is the framework's.

#### 3. Integration-test host

**File**: `tests/rewise.Tests/rewise.Tests.csproj`, `tests/rewise.Tests/ApiFactory.cs` (new)

**Intent**: Drive the real app over HTTP against a throwaway Postgres.

**Contract**: Add `Microsoft.AspNetCore.Mvc.Testing` 8.0.x. `ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime` owns a `postgres:18` container. It supplies the connection string through `UseSetting` (see Critical Implementation Details), runs `MigrateAsync` once, and exposes a helper that registers and logs in a fresh random account and returns an authenticated `HttpClient`. `PostgresFixture` keeps serving `MigrationTests`.

#### 4. Auth tests

**File**: `tests/rewise.Tests/AuthTests.cs` (new)

**Intent**: Pin the agreed behavior.

**Contract**: Tests:
- register → login returns tokens.
- duplicate email → 400 `DuplicateUserName`.
- 11-char password → 400 and 12-char → 200.
- wrong password → 401.
- 5 wrong passwords then the correct one → 401 (lockout).
- a route under `/api` without a token → 401.
- `/health` without a token → 200.
- refresh returns new tokens.
- after logout, refresh with the old refresh token → 401.

#### 5. REST client file

**File**: `rewise.http`

**Intent**: Drive the auth flow by hand from the editor.

**Contract**: Requests for register, login, refresh and logout, with the access token captured in a variable.

### Success Criteria:

#### Automated Verification:

- Solution builds with 0 warnings: `dotnet build rewise.sln`
- All tests pass, including `AuthTests`: `dotnet test rewise.sln`
- No vulnerable packages: `dotnet list rewise.csproj package --vulnerable --include-transitive`

#### Manual Verification:

- With the API running from VS (`http` profile), `rewise.http` register → login → logout → refresh gives 200 → 200 (tokens) → 204 → 401
- `/swagger` in Development lists only `/health` and the four `/api/auth/*` endpoints

**Implementation Note**: After completing this phase and all automated verification passes, pause here for manual confirmation from the human that the manual testing was successful before proceeding to the next phase.

---

## Phase 3: Isolation barrier

### Overview

Make FR-003 a mechanism: the `/api` group resolves the caller's account, and `RewiseDbContext` scopes every owned entity to it on read and on write. Add `GET /api/me`, and prove isolation with a test-only owned entity.

### Changes Required:

#### 1. Current account

**File**: `Data/ICurrentAccount.cs` (new), `Program.cs`

**Intent**: The one place a request's account id lives.

**Contract**: `ICurrentAccount { Guid? Id { get; } }` with a settable scoped implementation, registered with `AddScoped`. Outside a request (the startup check in Development, `dotnet ef`) `Id` is `null`.

#### 2. Group filter supplying the account id

**File**: `Api/CurrentAccountFilter.cs` (new), `Program.cs`

**Intent**: The endpoint filter that `CLAUDE.md` calls for: "whose filter supplies the caller's account id".

**Contract**: An `IEndpointFilter` on the `/api` group. For endpoints with `IAllowAnonymous` metadata it passes through. Otherwise it parses `ClaimTypes.NameIdentifier` as a `Guid` into `ICurrentAccount`; if the claim is missing or malformed it returns 401.

#### 3. Owned-entity barrier in the context

**File**: `Data/IAccountOwned.cs` (new), `Data/RewiseDbContext.cs`

**Intent**: An unscoped query of owned data becomes impossible by default, and a write cannot land in another account.

**Contract**:
- `IAccountOwned { Guid AccountId { get; set; } }`.
- The context takes `ICurrentAccount` through its constructor and exposes `CurrentAccountId`.
- `OnModelCreating` does three things for every entity type that implements `IAccountOwned`:
  - applies `HasQueryFilter(e => e.AccountId == CurrentAccountId)`, built per type (expression or a generic helper);
  - sets a required FK to `Account` with `DeleteBehavior.Restrict`;
  - adds an index on `AccountId`.
- `SaveChanges` / `SaveChangesAsync` handle added and modified owned entries:
  - **Added:** throw `InvalidOperationException` if `CurrentAccountId` is null; otherwise set `AccountId`.
  - **Modified:** throw if `AccountId` changed.
- Use `IgnoreQueryFilters()` only with a comment explaining why. No such use is introduced in this change.
- To let the test subclass add an entity, the context also accepts non-generic `DbContextOptions` through a `protected` constructor.

The global filter makes `null` → no rows (a Guid column never equals null), which is the fail-closed default.

#### 4. `GET /api/me`

**File**: `Api/MeEndpoints.cs` (new), `Program.cs`

**Intent**: The first authenticated endpoint the library screen calls to show who is logged in.

**Contract**: `GET /api/me` → `200 { email }` for the account in `ICurrentAccount`, and `401` without a token.

#### 5. Test fixture follows the constructor

**File**: `tests/rewise.Tests/PostgresFixture.cs`

**Intent**: `CreateContext()` compiles against the new constructor.

**Contract**: Pass an `ICurrentAccount` with `Id = null`.

#### 6. Isolation tests

**File**: `tests/rewise.Tests/IsolationTests.cs` (new)

**Intent**: Prove the barrier before real owned data exists.

**Contract**: A test-only `ProbeDbContext : RewiseDbContext` adds `Probe : IAccountOwned`. It uses its own database on the fixture container, created with `EnsureCreated`, so it never touches the migrations model. Tests:
- A writes two probes and B writes one; B's query sees only B's.
- a query with a null account sees none.
- adding a probe with a null account throws.
- changing a probe's `AccountId` throws.

Plus a `GET /api/me` test that two accounts each get their own email back.

### Success Criteria:

#### Automated Verification:

- Solution builds with 0 warnings: `dotnet build rewise.sln`
- All tests pass, including `IsolationTests` and the `/api/me` test: `dotnet test rewise.sln`
- The migration drift test still passes (no schema change from the barrier): `dotnet test rewise.sln --filter Model_has_no_changes_missing_a_migration`

#### Manual Verification:

- In `rewise.http`, `GET /api/me` with the login token returns the registered email, and without a token returns 401
- The API still starts from VS and logs `Postgres: connected` (the startup check works with no current account)

**Implementation Note**: After completing this phase and all automated verification passes, pause here for manual confirmation from the human that the manual testing was successful before proceeding to the next phase.

---

## Phase 4: Angular screens and docs

### Overview

Log in, register and log out from the browser, with an empty library behind a guard. Then update the project docs.

### Changes Required:

#### 1. Auth state service

**File**: `web/src/app/auth/auth.ts` (+ `auth.spec.ts`)

**Intent**: The single owner of the token state in the frontend.

**Contract**: `Auth` (`providedIn: 'root'`) keeps `{ accessToken, refreshToken, expiresAt }` in a signal persisted to `localStorage` under one key. Every storage access is wrapped in `try/catch`, and a failure behaves as logged out. It exposes:
- `isLoggedIn` (computed).
- `register(email, password)` → the POST, then `login`.
- `login(email, password)`.
- `refresh()`: single-flight, so concurrent callers share one in-flight request.
- `logout()`: POST `/api/auth/logout`. It clears the tokens even if that call fails.

Relative URLs only.

#### 2. Interceptor and guard

**File**: `web/src/app/auth/auth.interceptor.ts`, `web/src/app/auth/auth.guard.ts` (+ specs), `web/src/app/app.config.ts`, `web/src/app/app.routes.ts`

**Intent**: Attach the token, recover from expiry once, and keep anonymous users out of the library.

**Contract**:
- A functional `authInterceptor` is registered through `provideHttpClient(withFetch(), withInterceptors([authInterceptor]))`. It adds `Authorization: Bearer` to `/api/**` requests except `/api/auth/login|register|refresh`. On a 401 it calls `refresh()` once and retries the original request. If the refresh fails, it clears the tokens and navigates to `/login`.
- A functional `authGuard` sends anonymous users to `/login`.
- Routes: `/login`, `/register`, `/` (library, `canActivate: [authGuard]`), and `**` → `/`. Components are lazy-loaded if that fits the standalone setup.

#### 3. Screens

**File**: `web/src/app/login/`, `web/src/app/register/`, `web/src/app/library/` (component + template + CSS + spec each), `web/src/app/app.html`, `web/src/app/app.ts`

**Intent**: The visible part of the slice, in plain CSS like the shell.

**Contract**:
- **Login:** a reactive form (email and password, `@angular/forms` already a dependency), a submit button that is disabled while pending, a generic error on 401 and a link to register.
- **Register:** the same form plus a hint about the 12-character minimum. It maps `DuplicateUserName` to "An account with this email already exists", maps the password errors to a readable message, and after success goes to `/`.
- **Library:** calls `GET /api/me` and shows the email, an empty-state message ("No articles yet"), and a logout button that routes to `/login`.
- **Shell:** the `App` shell keeps the API status line and hosts `<router-outlet />`.

UI copy is in English, matching the shell's current strings ("API ok").

#### 4. Docs

**File**: `CLAUDE.md`, `context/deployment/deploy-plan.md`

**Intent**: Keep the project contracts true.

**Contract**:
- **`CLAUDE.md`, "Repository state":** accounts, the bearer scheme, the `/api` group and the barrier now exist.
- **`CLAUDE.md`, the two "assumed; confirm" notes:** confirm the group path, the `/health` exception and the account-id filter now that the first real endpoint exists.
- **`CLAUDE.md`, new stack bullet:** owned entities implement `IAccountOwned` and never use `IgnoreQueryFilters()` without a justification.
- **`deploy-plan.md` banner:** a short note that the grouping from the earlier "the group does not exist yet" note now exists, and that bearer tokens depend on the Data Protection key ring (auto-configured on Container Apps).

### Success Criteria:

#### Automated Verification:

- Frontend unit tests pass (auth service, interceptor refresh-and-retry and failure paths, guard, forms): `cd web && npm test -- --watch=false`
- Lint passes: `cd web && npm run lint`
- Production build passes: `cd web && npm run build`
- Backend suite still passes: `dotnet test rewise.sln`

#### Manual Verification:

- With the API (VS, `http`) and `npm start` running: register a new account → land on the library showing your email and the empty state
- Reload the page → still logged in; log out → redirected to `/login`; visiting `/` → redirected to `/login`
- Log in with a wrong password → generic error; register the same email again → the "already exists" message; an 11-char password → the length message
- Two accounts in two browsers (or one normal and one private window) each see their own email on the library

**Implementation Note**: After completing this phase and all automated verification passes, pause here for manual confirmation from the human that the manual testing was successful before proceeding to the next phase.

---

## Testing Strategy

### Unit Tests:

- Angular: `Auth` storage round-trip and a storage failure acting as logged out; the single-flight `refresh()`; the interceptor adding the header, skipping the auth endpoints, refreshing and retrying once on a 401, and clearing and redirecting when the refresh fails; the guard's redirect; the form validation and the error-message mapping.

### Integration Tests:

- `AuthTests` (Phase 2): the register/login/refresh/logout cycle, the password length boundary (11/12), duplicate email, lockout after 5 failures, 401 on protected routes, `/health` anonymous, and refresh rejected after logout.
- `IsolationTests` (Phase 3): cross-account read isolation, null-account fail-closed reads and writes, owner change rejected, and `/api/me` per account.
- `MigrationTests`: both migrations apply and there is no model drift.

### Manual Testing Steps:

1. `docker compose up -d`, `dotnet ef database update`, start the API from VS and run `npm start` in `web/`.
2. Register at `/register` → the library shows your email and "No articles yet".
3. Reload → still logged in. Log out → `/login`. Open `/` → `/login`.
4. Wrong password → generic error. Five wrong attempts → the correct password is also refused for 5 minutes.
5. In a private window, register a second account → it sees only its own email.

## Performance Considerations

None beyond defaults. Password hashing (PBKDF2, the Identity default) adds tens of milliseconds to register and login, and only there. The quiz-rhythm NFR concerns later slices.

## Migration Notes

`AddAccounts` is the first migration with tables, and it is additive. It follows the project rule: apply it with `dotnet ef database update` as a separate step, never through `Database.Migrate()` at startup. The local database has no data to preserve.

## References

- Roadmap slice: `context/foundation/roadmap.md` → S-01
- PRD: `context/foundation/prd.md` → FR-001, FR-002, FR-003, Access Control
- Frontend pattern: `web/src/app/health/health.ts`, `web/src/app/health/health.spec.ts`
- Test pattern: `tests/rewise.Tests/PostgresFixture.cs`, `tests/rewise.Tests/MigrationTests.cs`
- Prior plans: `context/archive/2026-09-29-local-dev-environment/plan.md`, `context/archive/2026-09-29-frontend-shell/plan.md`
- Framework pattern: .NET 8 `IdentityApiEndpointRouteBuilderExtensions` (login/refresh with `IdentityConstants.BearerScheme`)

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: Identity schema

#### Automated

- [x] 1.1 Solution builds with 0 warnings: `dotnet build rewise.sln` — 2e95e52
- [x] 1.2 Migration tests pass (both applied, no model drift): `dotnet test rewise.sln` — 2e95e52
- [x] 1.3 No vulnerable packages: `dotnet list rewise.csproj package --vulnerable --include-transitive` — 2e95e52

#### Manual

- [x] 1.4 `dotnet ef database update` against the Compose Postgres creates `asp_net_users` and the other user tables, with no role tables — 2e95e52

### Phase 2: Auth endpoints

#### Automated

- [x] 2.1 Solution builds with 0 warnings: `dotnet build rewise.sln` — 845569b
- [x] 2.2 All tests pass, including `AuthTests`: `dotnet test rewise.sln` — 845569b
- [x] 2.3 No vulnerable packages: `dotnet list rewise.csproj package --vulnerable --include-transitive` — 845569b

#### Manual

- [x] 2.4 `rewise.http` register → login → logout → refresh gives 200 → 200 (tokens) → 204 → 401 — 845569b
- [x] 2.5 `/swagger` in Development lists only `/health` and the four `/api/auth/*` endpoints — 845569b

### Phase 3: Isolation barrier

#### Automated

- [x] 3.1 Solution builds with 0 warnings: `dotnet build rewise.sln` — 35babfc
- [x] 3.2 All tests pass, including `IsolationTests` and the `/api/me` test: `dotnet test rewise.sln` — 35babfc
- [x] 3.3 The migration drift test still passes: `dotnet test rewise.sln --filter Model_has_no_changes_missing_a_migration` — 35babfc

#### Manual

- [x] 3.4 `GET /api/me` with the login token returns the registered email, and without a token returns 401 — 35babfc
- [x] 3.5 The API still starts from VS and logs `Postgres: connected` — 35babfc

### Phase 4: Angular screens and docs

#### Automated

- [x] 4.1 Frontend unit tests pass: `cd web && npm test -- --watch=false` — ef20c48
- [x] 4.2 Lint passes: `cd web && npm run lint` — ef20c48
- [x] 4.3 Production build passes: `cd web && npm run build` — ef20c48
- [x] 4.4 Backend suite still passes: `dotnet test rewise.sln` — ef20c48

#### Manual

- [x] 4.5 Register a new account → land on the library showing your email and the empty state — ef20c48
- [x] 4.6 Reload → still logged in; logout → `/login`; `/` while logged out → `/login` — ef20c48
- [x] 4.7 Wrong password → generic error; duplicate email and an 11-char password show their messages — ef20c48
- [x] 4.8 Two accounts in two browsers each see their own email on the library — ef20c48
