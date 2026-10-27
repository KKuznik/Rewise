#!/usr/bin/env node
// Git pre-commit (entry: .githooks/pre-commit): the §5 gates of context/foundation/test-plan.md for the staged scope.
// Unlike the Stop hook nothing here is best-effort: Docker down blocks, every gate of an active branch runs to the end,
// and any failure exits 1. The output goes to whoever ran `git commit` (the agent's Bash, a terminal, Visual Studio).
import { existsSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  run,
  tail,
  dockerUp,
  withoutBundleTable,
  dotnetBuildReport,
  dotnetTestFailures,
  isWeb,
  isDotnet,
  isContractFixture,
  isReviewer,
  reviewerDir as reviewerRel,
} from './gates.mjs';

const projectDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const webDir = path.join(projectDir, 'web');
const reviewerDir = path.join(projectDir, reviewerRel);
const MIN = 60_000;

const lines = (text) => text.split(/\r?\n/).map((f) => f.trim()).filter(Boolean);
// The git calls see the index git prepared for this commit (GIT_INDEX_FILE), so `--cached` is what gets committed.
const git = (args) => {
  const r = run(`git ${args}`, projectDir, 15_000);
  if (!r.ok) {
    process.stderr.write(`pre-commit: \`git ${args}\` failed, so the commit is blocked:\n${tail(r.out, 20)}\n`);
    process.exit(1);
  }
  return lines(r.out);
};

const staged = git('diff --cached --name-only --diff-filter=ACMRD');
// A contract fixture is also a web file: the frontend specs read it, ContractFixtureTests checks it against the API.
const dotnetActive = staged.some((f) => isDotnet(f) || isContractFixture(f));
const webActive = staged.some(isWeb);
const reviewerActive = staged.some(isReviewer);
if (!dotnetActive && !webActive && !reviewerActive) process.exit(0); // e.g. only .md: nothing to check

// The tools read the working tree, the commit takes the index. Both must hold the same bytes, or a green gate would
// vouch for code that is not being committed.
const unstaged = new Set(git('diff --name-only'));
const mixed = staged.filter((f) => unstaged.has(f));
const inScope = (f) =>
  (dotnetActive && (isDotnet(f) || isContractFixture(f))) || (webActive && isWeb(f)) || (reviewerActive && isReviewer(f));
const untracked = git('ls-files -o --exclude-standard').filter(inScope);
if (mixed.length > 0 || untracked.length > 0) {
  const parts = [];
  if (mixed.length > 0) parts.push(`Staged files that also have unstaged changes:\n${mixed.map((f) => `  ${f}`).join('\n')}`);
  if (untracked.length > 0) parts.push(`Untracked files the gates would check but the commit would not include:\n${untracked.map((f) => `  ${f}`).join('\n')}`);
  process.stderr.write(
    `pre-commit: the gates would not check the bytes being committed.\n\n${parts.join('\n\n')}\n\n` +
      'Stage the whole change (git add) or set the rest aside (e.g. git stash), then commit again.\n',
  );
  process.exit(1);
}

const report = [];
const fail = (gate, cmd, detail) => report.push(`[${gate}] ${cmd}\n${detail}`);

if (dotnetActive) {
  // A separate output tree under obj/: the API running from Visual Studio (F5) locks bin/, and the commit gate must not
  // test a stale DLL. obj/ is outside the SDK's default globs and the BarrierGuardTests scan, and RepositoryPaths still
  // finds rewise.sln above it. TreatWarningsAsErrors keeps a warning from passing on the second try: a warning alone
  // leaves the DLL written, so the next incremental build would skip the compiler and print nothing.
  const artifacts = '--artifacts-path obj/pre-commit';
  const buildCmd = `dotnet build rewise.sln ${artifacts} -p:TreatWarningsAsErrors=true -nologo -v q -clp:NoSummary`;
  const build = run(buildCmd, projectDir, 10 * MIN);
  const { blocking, locked } = dotnetBuildReport(build.out);
  if (build.timedOut) {
    fail('dotnet build', buildCmd, `Timed out.\n${tail(build.out, 40)}`);
  } else if (blocking.length > 0) {
    fail('dotnet build', buildCmd, `Errors/warnings (the baseline has 0 warnings):\n${tail(blocking.join('\n'))}`);
  } else if (locked) {
    // Should not happen with the separate output tree; if it does, block — never commit on a skipped gate.
    fail('dotnet build', buildCmd, 'Output files are locked. Stop the API in Visual Studio, then commit again.');
  } else if (!build.ok) {
    fail('dotnet build', buildCmd, tail(build.out));
  }

  const testCmd = `dotnet test rewise.sln --no-build ${artifacts} -nologo -v q --logger "console;verbosity=normal"`;
  if (!dockerUp(projectDir)) {
    fail('dotnet test', testCmd, 'Docker is not running: the integration tests need it (Testcontainers). Start Docker Desktop, then commit again.');
  } else if (build.ok) {
    const test = run(testCmd, projectDir, 15 * MIN);
    if (!test.ok) fail('dotnet test', testCmd, `${test.timedOut ? 'Timed out.\n' : ''}${tail(dotnetTestFailures(test.out), 200)}`);
  }
}

if (webActive) {
  const gates = [
    ['web lint', 'npm run lint', (out) => tail(out)],
    ['web typecheck (app)', 'npx ngc -p tsconfig.app.json --noEmit', (out) => tail(out)],
    ['web typecheck (spec)', 'npx ngc -p tsconfig.spec.json --noEmit', (out) => tail(out)],
    ['web test', 'npm test -- --watch=false', (out) => tail(withoutBundleTable(out), 150)],
    ['web build', 'npm run build', (out) => tail(withoutBundleTable(out))],
  ];
  for (const [gate, cmd, detail] of gates) {
    const r = run(cmd, webDir, 10 * MIN);
    if (!r.ok) fail(gate, `${cmd} (in web/)`, `${r.timedOut ? 'Timed out.\n' : ''}${detail(r.out)}`);
  }
}

if (reviewerActive) {
  // typecheck + test + build + `git diff --exit-code -- dist/`. The hook's git sees this commit's index, so a src/
  // change without a rebuilt, staged dist/ fails the last step: the build has just rewritten dist/ in the working tree.
  const cmd = 'npm run check';
  const where = `${cmd} (in ${reviewerRel}/)`;
  if (!existsSync(path.join(reviewerDir, 'node_modules'))) {
    fail('reviewer check', where, `No node_modules: run \`npm ci\` in ${reviewerRel}/, then commit again.`);
  } else {
    const r = run(cmd, reviewerDir, 5 * MIN);
    // The diff of a minified bundle is a few huge lines: report the cause, not the diff.
    const diffAt = r.out.search(/^diff --git a\/\S*\/dist\//m);
    const detail =
      diffAt >= 0
        ? `The staged dist/ does not match src/. The build has rewritten ${reviewerRel}/dist/ in the working tree: ` +
          'stage it (git add), then commit again.'
        : tail(r.out, 80);
    if (!r.ok) fail('reviewer check', where, `${r.timedOut ? 'Timed out.\n' : ''}${detail}`);
  }
}

if (report.length > 0) {
  process.stderr.write(`pre-commit: ${report.length} gate(s) failed, the commit is blocked.\n\n${report.join('\n\n')}\n`);
  process.exit(1);
}
process.exit(0);
