#!/usr/bin/env node
// Stop: sweep every file changed this turn (also files rewritten through Bash) before the agent finishes.
// web/: ESLint on changed web/src files, ngc typecheck (app + spec, templates included), the whole Vitest suite (~20 s).
// .NET: dotnet build rewise.sln (CS errors and warnings — the baseline has 0), then dotnet test when Docker is up.
// One retry: when this hook already sent the agent back, let it finish; the commit gate catches the rest.
import { readFileSync, existsSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import path from 'node:path';

let payload = {};
try {
  payload = JSON.parse(readFileSync(0, 'utf8') || '{}') ?? {};
} catch {
  payload = {};
}
// loop_count covers Cursor, which imports hooks from .claude/settings.json.
if (payload.stop_hook_active === true || Number(payload.loop_count ?? 0) > 0) process.exit(0);

const projectDir = process.env.CLAUDE_PROJECT_DIR || payload.cwd || process.cwd();
const webDir = path.join(projectDir, 'web');
const env = { ...process.env, NO_COLOR: '1', FORCE_COLOR: '0', DOTNET_CLI_UI_LANGUAGE: 'en' };
// CLAUDE.md: with this variable ContractFixtureTests rewrites the fixtures and passes — never in a gate.
delete env.UPDATE_CONTRACT_FIXTURES;

const run = (cmd, cwd, timeoutMs) => {
  const r = spawnSync(cmd, { cwd, env, shell: true, encoding: 'utf8', timeout: timeoutMs, maxBuffer: 64 * 1024 * 1024 });
  // ngc colours its output regardless of NO_COLOR; the reader is a model, not a terminal.
  const out = `${r.stdout ?? ''}${r.stderr ?? ''}`.replace(/\x1b\[[0-9;]*m/g, '');
  return { ok: r.status === 0, out, timedOut: r.error?.code === 'ETIMEDOUT' };
};
const tail = (text, lines = 120) => text.trimEnd().split(/\r?\n/).slice(-lines).join('\n');
// ng test prints the whole bundle table before the results; keep only what says why a test failed.
const withoutBundleTable = (text) =>
  text
    .split(/\r?\n/)
    .filter((l) => l.trim() !== '' && !/ \| /.test(l) && !/^\S*\s*Building\.\.\./.test(l))
    .join('\n');

const git = (args) => run(`git ${args}`, projectDir, 15_000);
const changed = [
  ...new Set(
    [git('diff --name-only HEAD'), git('ls-files -o --exclude-standard')]
      .flatMap((r) => (r.ok ? r.out.split(/\r?\n/) : []))
      .map((f) => f.trim())
      .filter(Boolean),
  ),
];
if (changed.length === 0) process.exit(0); // Q&A turn: nothing to check

const webChanged = changed.filter((f) => f.startsWith('web/') && !f.endsWith('.md'));
const lintFiles = webChanged
  .filter((f) => /^web\/src\/.+\.(ts|html)$/.test(f) && existsSync(path.join(projectDir, f)))
  .map((f) => f.slice('web/'.length));
const dotnetChanged = changed.some(
  (f) => !f.startsWith('web/') && (/\.(cs|csproj|sln|props|targets)$/.test(f) || /(^|\/)appsettings[^/]*\.json$/.test(f)),
);

const report = [];

if (webChanged.length > 0) {
  if (lintFiles.length > 0) {
    const r = run(`npx eslint --quiet ${lintFiles.map((f) => `"${f}"`).join(' ')}`, webDir, 30_000);
    if (!r.ok) report.push(`ESLint errors in changed web files:\n${tail(r.out)}`);
  }
  for (const tsconfig of ['tsconfig.app.json', 'tsconfig.spec.json']) {
    const r = run(`npx ngc -p ${tsconfig} --noEmit`, webDir, 45_000);
    if (!r.ok) report.push(`Typecheck (ngc -p web/${tsconfig}) fails:\n${tail(r.out)}`);
  }
  const r = run('npx ng test --watch=false', webDir, 60_000);
  if (!r.ok) report.push(`Web tests (ng test) fail${r.timedOut ? ' (timed out)' : ''}:\n${tail(withoutBundleTable(r.out), 150)}`);
}

if (dotnetChanged) {
  const build = run('dotnet build rewise.sln -nologo -v q -clp:NoSummary', projectDir, 90_000);
  const diagnostics = [...new Set(build.out.split(/\r?\n/).filter((l) => /: (error|warning) [A-Z]+\d+/.test(l)))];
  // API running from Visual Studio (F5) locks bin/: the copy fails after compiling. Not a code defect — skip, do not block.
  const isLock = (l) => /: (error|warning) MSB30(21|26|27)\b/.test(l);
  const blocking = diagnostics.filter((l) => !isLock(l));
  const locked = diagnostics.some(isLock);

  if (blocking.length > 0) {
    report.push(`dotnet build rewise.sln reports errors/warnings (the baseline has 0 warnings):\n${tail(blocking.join('\n'))}`);
  } else if (!build.ok && !locked) {
    report.push(`dotnet build rewise.sln fails:\n${tail(build.out)}`);
  } else if (build.ok && run('docker info', projectDir, 15_000).ok) {
    // Integration tests need Docker (Testcontainers). Without it they are left to the commit gate.
    // -v q alone drops the assertion message; the console logger at normal keeps it, but also every passed test
    // and the app's own logs (EF Core SQL). Keep only the "Failed <test>" blocks and the totals.
    const test = run('dotnet test rewise.sln --no-build -nologo -v q --logger "console;verbosity=normal"', projectDir, 120_000);
    if (!test.ok) {
      const blocks = [];
      let current = null;
      for (const l of test.out.split(/\r?\n/)) {
        if (/^ {2}Failed \S/.test(l)) {
          current = [l];
          blocks.push(current);
        } else if (current && (/^ {2}(Passed|Skipped) \S/.test(l) || /^(info|warn|dbug|fail|trce|crit): /.test(l) || l.startsWith('[') || current.length >= 25)) {
          current = null;
        } else if (current && l.trim() !== '') {
          current.push(l);
        }
      }
      const totals = test.out.split(/\r?\n/).filter((l) => /^\s*(Total tests|Passed|Failed|Skipped):/.test(l));
      const detail = blocks.length > 0 ? [...blocks.map((b) => b.join('\n')), ...totals].join('\n') : tail(test.out, 150);
      report.push(`dotnet test rewise.sln fails${test.timedOut ? ' (timed out)' : ''}:\n${tail(detail, 200)}`);
    }
  }
}

if (report.length > 0) {
  process.stderr.write(`Fix these before you finish:\n\n${report.join('\n\n')}\n`);
  process.exit(2);
}
process.exit(0);
