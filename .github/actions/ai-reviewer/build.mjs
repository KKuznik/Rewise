// Bundles src/main.ts into dist/review.js, which the action runs without node_modules. The output is committed and
// `npm run check` diffs it against the source, so the build must be deterministic (esbuild adds no timestamps).
import { build } from 'esbuild';

await build({
  entryPoints: ['src/main.ts'],
  outfile: 'dist/review.js',
  bundle: true,
  platform: 'node',
  target: 'node22',
  format: 'esm',
  legalComments: 'none',
  logLevel: 'warning',
  // Some bundled dependencies are CommonJS and require() Node builtins, which an ESM bundle cannot do on its own.
  banner: { js: "import { createRequire } from 'node:module'; const require = createRequire(import.meta.url);" },
});
