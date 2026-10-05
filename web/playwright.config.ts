import { resolve } from 'node:path';
import { defineConfig, devices } from '@playwright/test';

// Run through `npm run e2e`: tests/e2e/prepare.mjs brings up Postgres and applies migrations first.
// Deviations from the /10x-e2e-setup template (context/foundation/test-stack.md, ## E2E):
// - the web server is `ng serve`, not build + preview: only the dev server applies proxy.conf.json
//   (/health and /api → http://localhost:5084), and that proxy is part of what the smoke test covers;
// - a second webServer entry runs the API (Development, `Sample` generator), so the browser talks to
//   the real API and database — no HTTP mocks;
// - no setup project or storageState: the test registers a fresh account in the flow (risk #8);
// - installed Google Chrome (channel 'chrome'): the bundled Chromium download fails on the company
//   network (TLS interception, SELF_SIGNED_CERT_IN_CHAIN).

// 4200 is the Angular CLI default for `ng serve` (web/angular.json sets no port).
// E2E_PORT overrides it when that port is taken on this machine.
const PORT = Number(process.env.E2E_PORT ?? 4200);
const baseURL = `http://localhost:${PORT}`;

// Fixed by proxy.conf.json and the `http` launch profile (Properties/launchSettings.json).
const API_URL = 'http://localhost:5084';

export default defineConfig({
  testDir: './tests/e2e',
  forbidOnly: !!process.env.CI,
  // A smoke test should fail on the first broken joint, not be retried into green.
  retries: 0,
  workers: 1,
  reporter: [['list'], ['html', { open: 'never' }]],
  use: {
    baseURL,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: [
    {
      name: 'chromium',
      use: { ...devices['Desktop Chrome'], channel: 'chrome' },
    },
  ],
  webServer: [
    {
      // An API started from Visual Studio (F5, `http` profile) is reused.
      command: 'dotnet run --project rewise.csproj --launch-profile http',
      cwd: resolve(__dirname, '..'),
      // The free, deterministic generator — even after appsettings.Development.json switches to OpenAI.
      // A reused API (VS F5) is outside this setting: it must run with `Sample` too.
      env: { Generation__Generator: 'Sample' },
      url: `${API_URL}/health`,
      reuseExistingServer: !process.env.CI,
      // A cold `dotnet run` builds the project first.
      timeout: 180_000,
    },
    {
      command: `npm start -- --port ${PORT}`,
      url: baseURL,
      reuseExistingServer: !process.env.CI,
      timeout: 180_000,
    },
  ],
});
