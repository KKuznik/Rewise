# Account registration and login (S-01) — Plan Brief

> Full plan: `context/changes/account-registration-and-login/plan.md`

## What & Why

A user can register with email and password, log in, log out, and after logging in see their own empty library (FR-001, FR-002). This is the first slice on the roadmap. It is also where FR-003, "no account sees another's data", has to become a mechanism rather than a convention, because every later query (articles, questions, answers) goes through it and registration is open.

## Starting Point

The API has only `/health` and an empty `RewiseDbContext` with one empty migration, and it has no authentication scheme. The Angular shell in `web/` is one page that shows the API status, with no routes and no interceptor. The tests run on Testcontainers Postgres 18.

## Desired End State

`/api/auth/{register,login,refresh,logout}` issue and revoke .NET 8 bearer tokens. Everything else under `/api` requires a token, and a group filter supplies the caller's account id. `RewiseDbContext` filters every `IAccountOwned` entity to that account, fails closed without one, and stamps the owner on insert. In the browser, the user registers, lands on a guarded library showing their email and "No articles yet", stays logged in across reloads, and can log out.

## Key Decisions Made

| Decision | Choice | Why (1 sentence) |
| --- | --- | --- |
| Identity mechanism | ASP.NET Core Identity + our own thin register/login/refresh/logout endpoints, bearer scheme | Framework-grade hashing and lockout without exposing `MapIdentityApi`'s unused email/2FA/manage endpoints, and no .NET 9+ API |
| Isolation barrier | `/api` group filter → scoped `ICurrentAccount` + EF global query filter on `IAccountOwned` + owner stamping in `SaveChanges` | A forgotten `Where` can no longer leak data; null account means zero rows |
| "Empty library" | `GET /api/me` + a static empty state; barrier proven with a test-only owned entity | No speculative articles schema before S-02 plans it |
| Token storage | `localStorage` + interceptor with single-flight refresh on 401 | Stays logged in for ~14 days, which fits the "come back periodically" habit; Angular's escaping mitigates XSS |
| Registration policy | No email confirmation; password ≥ 12 chars, no forced character classes; lockout after 5 failures for 5 min | No remote email service in the local-only phase; length beats composition rules |
| Logout | Server rotates the security stamp (refresh tokens die) + client clears storage | A copied refresh token dies at logout, not 14 days later |
| Abuse limits | None in S-01; the per-account generation limit is decided in S-02 | The limit belongs where the model cost arises; nothing is public until F-01 |

## Scope

**In scope:**
- Identity user tables (`AddAccounts` migration), the password and lockout policy
- The bearer scheme, the `/api` group and the four auth endpoints
- `ICurrentAccount`, the `IAccountOwned` barrier and `GET /api/me`
- Angular: `Auth` service, interceptor, guard, and the login, register and library screens
- Integration tests (WebApplicationFactory + Testcontainers), Vitest specs, `rewise.http`, and `CLAUDE.md` / `deploy-plan.md` notes

**Out of scope:**
- Email confirmation, reset password, 2FA, account management and roles/admin
- Rate limiting and per-account limits (S-02), the articles table (S-02), Postgres RLS
- CORS and the API base URL (F-01), and external identity providers

## Architecture / Approach

Angular calls relative `/api/*` URLs through the dev proxy. The interceptor attaches `Bearer <accessToken>`. ASP.NET Core authenticates with the `BearerToken` handler (tokens protected by Data Protection). The `/api` group's endpoint filter copies the `NameIdentifier` claim into the scoped `ICurrentAccount`, which `RewiseDbContext` reads in its global query filter and in its `SaveChanges` stamping. The auth endpoints sit in an `AllowAnonymous` subgroup, and logout alone requires a token.

## Phases at a Glance

| Phase | What it delivers | Key risk |
| --- | --- | --- |
| 1. Identity schema | `Account`, `IdentityUserContext`, policy, `AddAccounts` migration | Accidentally pulling in role tables or breaking the drift test |
| 2. Auth endpoints | Bearer scheme, `/api` group, register/login/refresh/logout, `AuthTests` | Refresh that skips security-stamp validation makes logout a no-op |
| 3. Isolation barrier | `ICurrentAccount`, group filter, global filter + stamping, `/api/me`, `IsolationTests` | Filter referencing a captured value instead of a context member (model caching) |
| 4. Angular + docs | Auth service, interceptor, guard, three screens, doc updates | Refresh races with parallel 401s without single-flight |

**Prerequisites:** F-02 and F-03 done (they are); Docker running for `dotnet test`; Compose Postgres up for the manual checks.
**Estimated effort:** ~3–4 sessions across 4 phases.

## Open Risks & Assumptions

- After logout, an access token stays valid until it expires (1 h). This is accepted, and there is no per-request stamp check.
- In the Compose `full` profile the Data Protection keys are ephemeral, so a container restart logs everyone out (local only; Container Apps auto-configures them).
- Open registration without a limit is safe only while nothing is public; S-02 must decide the per-account limit.
- `WebApplicationFactory` must supply the connection string before `Program.cs` reads it (`UseSetting` or an environment variable).

## Success Criteria (Summary)

- A new user registers, sees their empty library with their email, stays logged in across reloads and can log out.
- A second account never sees the first account's data: proven by `IsolationTests` against real Postgres, and visible in two browsers.
- `dotnet test rewise.sln` and the `web/` test, lint and build all pass.
