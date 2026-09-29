<!-- IMPL-REVIEW-REPORT -->
# Implementation Review: Frontend Shell (F-02)

- **Plan**: context/changes/frontend-shell/plan.md
- **Scope**: Full plan
- **Reviewed phases**: 1, 2, 3
- **Date**: 2026-09-29
- **Verdict**: APPROVED
- **Findings**: 0 critical, 2 warnings, 2 observations

## Verdicts

| Dimension | Verdict |
|-----------|---------|
| Plan Adherence | PASS |
| Scope Discipline | PASS |
| Safety & Quality | PASS |
| Architecture | WARNING |
| Pattern Consistency | WARNING |
| Success Criteria | PASS |

Success criteria re-run on 2026-09-29, all green:
- `npm test -- --watch=false`: 9/9
- `npm run lint`: pass
- `npm run build`: pass
- `npm audit --omit=dev --audit-level=high`: 0 vulnerabilities
- no `web/.git`
- `Program.cs` untouched
- `dotnet build rewise.sln`: 0 warnings
- `dotnet test rewise.sln`: 2/2
- documentation greps: pass

Manual items 1.7, 2.6–2.8 and 3.3 were confirmed by the author.

## Findings

### F1 — F-01 needs a configurable API base URL, not just CORS

- **Severity**: ⚠️ WARNING
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Architecture
- **Location**: context/deployment/deploy-plan.md:35
- **Detail**: `web/src/app/health/health.ts:15`, and every future `/api` call, uses a relative URL. On Static Web Apps a relative URL goes to the SWA origin, not to Container Apps. Linked backends need the SWA Standard tier, so they are not available on Free. The banner only records CORS, so F-01 would find the missing base URL late. Line 285 ("Brak frontendu") is also out of date.
- **Fix**: Add a second item to the F-01 bullet in the banner: the API base URL must come from configuration (an environment file at build time, or a runtime `config.json`, applied through an `HttpClient` interceptor). Also update line 285.
  - Strength: F-01 starts knowing both halves of the cross-origin problem. The change is documentation only, and today's code stays as planned.
  - Tradeoff: The choice between build-time and runtime config is left to F-01.
  - Confidence: MED — the claim that linked backends are Standard-only comes from the reviewer and was not re-checked against the docs in this session.
  - Blind spot: SWA pricing or features may have changed.
- **Decision**: FIXED

### F2 — Root `.gitignore` hides `web/.vscode/`, so the re-include rules in `web/.gitignore` never apply

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: web/.gitignore:24
- **Detail**: The root `.gitignore:8` rule `.vscode/` excludes `web/.vscode/`. Git does not descend into an excluded directory, so the rules `!.vscode/settings.json` … `!.vscode/mcp.json` never take effect. The file reads as if these configs are kept when they are not. `mcp.json` configures an MCP server, which conflicts with the CLAUDE.md rule "Add an MCP server only after…".
- **Fix**: Remove the four `!.vscode/...` re-include rules from `web/.gitignore`, so it states the intent (VS Code configs are not committed).
- **Decision**: FIXED

### F3 — `packageManager: npm@10.9.0` pins the npm version that crashes; no `engines`

- **Severity**: 💬 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: web/package.json:13
- **Detail**: The field pins the npm version that CLAUDE.md describes as crashing on a fresh resolve. If Corepack is ever enabled, it would enforce that version. There is no `engines.node`, although Angular 21 requires `^20.19 || ^22.12 || >=24`.
- **Fix**: Leave as is for now. Revisit during the Node update / `ng update` to 22. (Applied instead: `packageManager` dropped, `engines.node` set to Angular 21's range; lockfile root synced with npm 10.9.0.)
- **Decision**: FIXED

### F4 — Health check has no timeout

- **Severity**: 💬 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: web/src/app/health/health.ts:15
- **Detail**: If the API accepts the connection but never answers, the page stays on "Checking API…" indefinitely. When the API is down, the proxy returns an error quickly, so this case is rare.
- **Fix**: Add `timeout(5000)` before `catchError`.
- **Decision**: FIXED
