# Test stack

## E2E

<!-- Written by /10x-e2e-setup. Re-run it to change this section; other skills only read it. -->

- runner: Playwright Test, @playwright/test 1.63.0
- config: web/playwright.config.ts
- single-spec command: npm run e2e -- tests/e2e/smoke.spec.ts (in web/; `npm run e2e` runs tests/e2e/prepare.mjs first — Postgres from Compose with --wait, dotnet tool restore, dotnet ef database update — because Playwright 1.63 starts webServer before globalSetup and the API's /health does not touch the database; a bare `npx playwright test` skips that preparation)
- full-suite command: npm run e2e (in web/)
- base URL: http://localhost:4200
- port: 4200 (detected from the Angular CLI default for `ng serve`; web/angular.json sets no port; detected default 4200, override with E2E_PORT). The API port 5084 is fixed by web/proxy.conf.json and the `http` launch profile
- web server command: npm start -- --port ${PORT} (ng serve, not build + preview: there is no preview script, and only the dev server applies proxy.conf.json, which risk #8 covers); a second webServer entry runs the API: dotnet run --project rewise.csproj --launch-profile http (cwd: repository root, url http://localhost:5084/health; Development; env Generation__Generator=Sample pins the free generator even after appsettings.Development.json switches to OpenAI — a reused VS F5 API must run with Sample too; connection string from user-secrets); reuseExistingServer outside CI for both — an `ng serve` of another project on the port is reused silently, so the test first asserts the Rewise brand link and "API ok"
- auth setup project: none — the only test registers a fresh account in the flow (risk #8 is the signed-out path); no E2E_USERNAME / E2E_PASSWORD
- storageState: none
- seed: web/tests/e2e/smoke.spec.ts — protects #8: a new user gets through the minimal flow in the real browser on the real API and database (seed = the registration → library leg; /10x-e2e extends the same single test). Data: the local dev database `rewise`; each run leaves one account (no account deletion in the MVP; the account barrier isolates runs)
- browser: installed Google Chrome (project `chromium`, channel 'chrome') — `npx playwright install chromium` fails on the company network (TLS interception, SELF_SIGNED_CERT_IN_CHAIN); after a Chrome update ahead of Playwright, upgrade @playwright/test
- browser CLI: npx -y @playwright/cli@0.1.22 (pinned; no global install), command skill at .claude/skills/playwright-cli/SKILL.md; use a named session: -s=rewise; run it from web/ and keep `state-save` files and screenshots under .playwright-cli/ (git-ignored) — a saved state carries the bearer tokens from localStorage
- updated: 2026-10-05
