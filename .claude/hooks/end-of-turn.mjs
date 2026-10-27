#!/usr/bin/env node
// Stop: sweep every file changed this turn (also files rewritten through Bash) before the agent finishes.
// web/: ESLint on changed web/src files, ngc typecheck (app + spec, templates included), the whole Vitest suite (~20 s).
// .NET: dotnet build rewise.sln (CS errors and warnings — the baseline has 0), then dotnet test: the whole suite when
// Docker is up, otherwise only the Category=NoDocker classes; the integration tests are then left to the commit gate
// (.githooks/pre-commit), which runs the full suite and blocks without Docker.
// CI reviewer (.github/actions/ai-reviewer): typecheck, tests and the dist/ build — the commit gate's `npm run check`
// without its last step (dist/ vs the index), which would fail on every unstaged rebuild; the build here keeps dist/ in step.
// One retry: when this hook already sent the agent back, let it finish; the commit gate catches the rest.
// Mechanics (env without UPDATE_CONTRACT_FIXTURES, output parsing, path classes) are shared with .githooks/pre-commit.mjs.
import { readFileSync, existsSync } from 'node:fs';
import path from 'node:path';
import {
  run,
  tail,
  dockerUp,
  withoutBundleTable,
  dotnetBuildReport,
  dotnetTestFailures,
  isWeb,
  isWebSource,
  isDotnet,
  isReviewer,
  reviewerDir as reviewerRel,
} from '../../.githooks/gates.mjs';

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
const reviewerDir = path.join(projectDir, reviewerRel);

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

const webChanged = changed.filter(isWeb);
const lintFiles = webChanged
  .filter((f) => isWebSource(f) && existsSync(path.join(projectDir, f)))
  .map((f) => f.slice('web/'.length));
const dotnetChanged = changed.some(isDotnet);
const reviewerChanged = changed.some(isReviewer);

const report = [];
const notes = [];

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
  // TreatWarningsAsErrors: a warning alone leaves the DLL written, so the next incremental build skips the compiler and
  // prints nothing — the warning would block one turn and then vanish (mutation Q1, phase 3). As in the commit gate.
  const build = run('dotnet build rewise.sln -p:TreatWarningsAsErrors=true -nologo -v q -clp:NoSummary', projectDir, 90_000);
  // A locked bin/ (API running from Visual Studio, F5) is not a code defect: it does not block here, and skips the tests.
  const { blocking, locked } = dotnetBuildReport(build.out);

  if (blocking.length > 0) {
    report.push(`dotnet build rewise.sln reports errors/warnings (the baseline has 0 warnings):\n${tail(blocking.join('\n'))}`);
  } else if (!build.ok && !locked) {
    report.push(`dotnet build rewise.sln fails:\n${tail(build.out)}`);
  } else if (build.ok) {
    // Integration tests need Docker (Testcontainers). Without it only the classes marked [Trait("Category", "NoDocker")]
    // run here; a new class without the trait runs only in the commit gate.
    const docker = dockerUp(projectDir);
    const filter = docker ? '' : ' --filter Category=NoDocker';
    const cmd = `dotnet test rewise.sln --no-build${filter} -nologo -v q --logger "console;verbosity=normal"`;
    const test = run(cmd, projectDir, 120_000);
    if (!test.ok) {
      report.push(`${cmd.split(' -nologo')[0]} fails${test.timedOut ? ' (timed out)' : ''}:\n${tail(dotnetTestFailures(test.out), 200)}`);
    } else if (!docker) {
      notes.push(
        'Docker is not running, so only the Category=NoDocker tests ran (passed). The integration tests (test-plan ' +
          '#1 contract fixtures, #2 post-add signal, #5 account barrier and API route registry, #6 answer-key leak) ' +
          'run in the commit gate (.githooks/pre-commit), which blocks the commit until Docker is up.',
      );
    }
  }
}

if (reviewerChanged) {
  // The harness kills this hook at 180 s (.claude/settings.json) and the web or .NET branch can use all of it; a killed
  // hook checks nothing, so in a mixed turn the reviewer is left to the commit gate.
  if (webChanged.length > 0 || dotnetChanged) {
    notes.push(`Reviewer checks skipped this turn (web/.NET checks ran): the commit gate runs \`npm run check\` in ${reviewerRel}/.`);
  } else if (!existsSync(path.join(reviewerDir, 'node_modules'))) {
    notes.push(`No node_modules in ${reviewerRel}/, so the reviewer checks did not run: run \`npm ci\` there.`);
  } else {
    const cmd = 'npm run typecheck && npm test && npm run build';
    const r = run(cmd, reviewerDir, 60_000);
    if (!r.ok) report.push(`Reviewer checks (${cmd} in ${reviewerRel}/) fail${r.timedOut ? ' (timed out)' : ''}:
${tail(r.out)}`);
  }
}

if (report.length > 0) {
  process.stderr.write(`Fix these before you finish:\n\n${report.join('\n\n')}\n`);
  process.exit(2);
}
// Information, not an error: no block.
if (notes.length > 0) process.stderr.write(`${notes.join('\n')}\n`);
process.exit(0);
