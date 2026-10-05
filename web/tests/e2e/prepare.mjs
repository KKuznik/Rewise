// Prepares the local stack for `npm run e2e`, before Playwright starts its web servers.
// Not a globalSetup: Playwright 1.63 starts webServer before globalSetup, and the API answers
// /health without a database, so registration would hit a missing schema.
//
// 1. Postgres from Docker Compose, healthy (`--wait` uses the healthcheck in docker-compose.yml).
// 2. Local dotnet-ef (`dotnet tool restore`) and `dotnet ef database update` on the database the API
//    uses (connection string from user-secrets, as for F5). Migrations are idempotent.
//    When an API already answers on :5084 (Visual Studio F5), it holds bin/, so the update runs
//    with --no-build on the assembly that API was built from.
import { spawnSync } from 'node:child_process';
import { resolve } from 'node:path';

const repoRoot = resolve(import.meta.dirname, '../../..');

function run(command, args, hint) {
  console.log(`[e2e prepare] ${command} ${args.join(' ')}`);
  const result = spawnSync(command, args, { cwd: repoRoot, stdio: 'inherit' });
  if (result.error || result.status !== 0) {
    const reason = result.error ? result.error.message : `exit code ${result.status}`;
    console.error(
      `\n[e2e prepare] failed: ${command} ${args.join(' ')} (${reason})\n[e2e prepare] ${hint}`,
    );
    process.exit(1);
  }
}

async function apiIsRunning() {
  try {
    const response = await fetch('http://localhost:5084/health', {
      signal: AbortSignal.timeout(2000),
    });
    // The body Program.cs returns — another app answering 200 on the port is not this API.
    return response.ok && (await response.json()).status === 'ok';
  } catch {
    return false;
  }
}

run(
  'docker',
  ['compose', 'up', '-d', '--wait', 'postgres'],
  'Is Docker running, and does the repository root have a .env copied from .env.example?',
);
run(
  'dotnet',
  ['tool', 'restore'],
  'The local dotnet-ef tool could not be restored (.config/dotnet-tools.json).',
);

const reuseApi = await apiIsRunning();
run(
  'dotnet',
  ['ef', 'database', 'update', ...(reuseApi ? ['--no-build'] : [])],
  reuseApi
    ? 'An API already answers on :5084, so the update ran with --no-build: was it built from this checkout (bin/ present)? Is ConnectionStrings:Rewise set in dotnet user-secrets?'
    : 'Is ConnectionStrings:Rewise set in dotnet user-secrets (CLAUDE.md, Commands → Local dependencies)?',
);
