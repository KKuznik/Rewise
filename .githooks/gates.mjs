// Shared gate mechanics for the commit gate (.githooks/pre-commit.mjs) and the agent's Stop hook
// (.claude/hooks/end-of-turn.mjs). The two differ in policy (what blocks, what is best-effort), not in how a command
// runs or how its output is read — keeping that here stops the parsing and the skipped diagnostics from drifting apart.
import { spawnSync } from 'node:child_process';

export const env = { ...process.env, NO_COLOR: '1', FORCE_COLOR: '0', DOTNET_CLI_UI_LANGUAGE: 'en' };
// CLAUDE.md: with this variable ContractFixtureTests rewrites the fixtures and passes — never in a gate.
delete env.UPDATE_CONTRACT_FIXTURES;

export const run = (cmd, cwd, timeoutMs) => {
  const r = spawnSync(cmd, { cwd, env, shell: true, encoding: 'utf8', timeout: timeoutMs, maxBuffer: 64 * 1024 * 1024 });
  // ngc colours its output regardless of NO_COLOR; the reader is a model or a commit dialog, not a terminal.
  const out = `${r.stdout ?? ''}${r.stderr ?? ''}`.replace(/\x1b\[[0-9;]*m/g, '');
  return { ok: r.status === 0, out, timedOut: r.error?.code === 'ETIMEDOUT' };
};

export const tail = (text, lines = 120) => text.trimEnd().split(/\r?\n/).slice(-lines).join('\n');

// Integration tests need Docker (Testcontainers).
export const dockerUp = (cwd) => run('docker info', cwd, 15_000).ok;

// ng test prints the whole bundle table before the results; keep only what says why a test failed.
export const withoutBundleTable = (text) =>
  text
    .split(/\r?\n/)
    .filter((l) => l.trim() !== '' && !/ \| /.test(l) && !/^\S*\s*Building\.\.\./.test(l))
    .join('\n');

// dotnet build output → the diagnostics that block (errors and warnings; the baseline has 0 warnings) and whether
// bin/ is locked. The API running from Visual Studio (F5) locks bin/: the copy fails after compiling, which is not a
// code defect — the caller decides whether that skips or blocks.
const isLock = (l) => /: (error|warning) MSB30(21|26|27)\b/.test(l);
export const dotnetBuildReport = (out) => {
  const diagnostics = [...new Set(out.split(/\r?\n/).filter((l) => /: (error|warning) [A-Z]+\d+/.test(l)))];
  return { blocking: diagnostics.filter((l) => !isLock(l)), locked: diagnostics.some(isLock) };
};

// -v q alone drops the assertion message; the console logger at normal keeps it, but also every passed test and the
// app's own logs (EF Core SQL). Keep only the "Failed <test>" blocks and the totals (English output: DOTNET_CLI_UI_LANGUAGE).
export const dotnetTestFailures = (out) => {
  const blocks = [];
  let current = null;
  for (const l of out.split(/\r?\n/)) {
    if (/^ {2}Failed \S/.test(l)) {
      current = [l];
      blocks.push(current);
    } else if (current && (/^ {2}(Passed|Skipped) \S/.test(l) || /^(info|warn|dbug|fail|trce|crit): /.test(l) || l.startsWith('[') || current.length >= 25)) {
      current = null;
    } else if (current && l.trim() !== '') {
      current.push(l);
    }
  }
  const totals = out.split(/\r?\n/).filter((l) => /^\s*(Total tests|Passed|Failed|Skipped):/.test(l));
  return blocks.length > 0 ? [...blocks.map((b) => b.join('\n')), ...totals].join('\n') : tail(out, 150);
};

// Path classifier (repository-relative, forward slashes as git prints them).
export const isWeb = (f) => f.startsWith('web/') && !f.endsWith('.md');
// Same scope as `ng lint` (angular.json lintFilePatterns: src/**/*.ts, src/**/*.html).
export const isWebSource = (f) => /^web\/src\/.+\.(ts|html)$/.test(f);
export const isDotnet = (f) =>
  !f.startsWith('web/') && (/\.(cs|csproj|sln|props|targets)$/.test(f) || /(^|\/)appsettings[^/]*\.json$/.test(f));
// Written by ContractFixtureTests: a hand edit can stay type-valid for the frontend and still not be what the API returns.
export const isContractFixture = (f) => /^web\/src\/testing\/contract\/[^/]+\.json$/.test(f);
// The CI code reviewer (its own package; dist/review.js is committed and must match src/). Workflows under
// .github/workflows/ stay outside the gates: actionlint needs Docker, so it is a manual command (CLAUDE.md).
export const reviewerDir = '.github/actions/ai-reviewer';
export const isReviewer = (f) => f.startsWith(`${reviewerDir}/`) && !f.endsWith('.md');
