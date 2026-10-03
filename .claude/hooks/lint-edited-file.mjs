#!/usr/bin/env node
// PostToolUse (Write|Edit): ESLint on the one file the agent just edited, if it is web/src/**/*.{ts,html}.
// Claude sees only exit 2 + stderr; everything else (incl. exit 1) reaches nobody.
import { readFileSync, existsSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import path from 'node:path';

let payload = {};
try {
  payload = JSON.parse(readFileSync(0, 'utf8') || '{}') ?? {};
} catch {
  process.exit(0); // empty or unparseable payload: nothing to check
}

const file = payload?.tool_input?.file_path ?? payload?.tool_input?.path ?? payload?.tool_response?.filePath;
if (typeof file !== 'string' || file === '') process.exit(0);

const projectDir = process.env.CLAUDE_PROJECT_DIR || payload.cwd || process.cwd();
const webDir = path.join(projectDir, 'web');
const abs = path.resolve(projectDir, file);
const rel = path.relative(webDir, abs).split(path.sep).join('/');

// Same scope as `ng lint` (angular.json lintFilePatterns: src/**/*.ts, src/**/*.html).
if (!rel.startsWith('src/') || !/\.(ts|html)$/.test(rel) || !existsSync(abs)) process.exit(0);

const env = { ...process.env, NO_COLOR: '1', FORCE_COLOR: '0' };
const r = spawnSync(`npx eslint --quiet "${rel}"`, { cwd: webDir, env, shell: true, encoding: 'utf8', timeout: 25_000 });
if (r.status !== 0) {
  process.stderr.write(`ESLint reported errors in web/${rel}:\n${(r.stdout ?? '') + (r.stderr ?? '')}`.trimEnd() + '\n');
  process.exit(2);
}
process.exit(0);
