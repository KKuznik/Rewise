// Runs the local promptfoo CLI with telemetry, sharing, update checks and cache off,
// keeping its database and results in evals/.promptfoo/ (git-ignored).
// npm runs scripts through cmd.exe on Windows, so the env is set here, not in package.json.
import { spawnSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const packageDir = join(dirname(fileURLToPath(import.meta.url)), "..");
const configDir = join(packageDir, "evals", ".promptfoo");
const [command, ...rest] = process.argv.slice(2);

let args;
if (command === "eval") {
  if (!process.env.OPENROUTER_API_KEY) {
    console.error("OPENROUTER_API_KEY is not set; set it in your own shell before npm run eval.");
    process.exit(1);
  }
  args = [
    "eval",
    "-c", "evals/promptfooconfig.yaml",
    "--no-cache",
    "-o", "evals/.promptfoo/output/latest.json",
    "-o", "evals/.promptfoo/output/latest.html",
    ...rest,
  ];
} else if (command === "view") {
  args = ["view", ...rest];
} else {
  console.error("Usage: node evals/run.mjs <eval|view> [promptfoo args]");
  process.exit(1);
}

const promptfooDir = join(packageDir, "node_modules", "promptfoo");
const { bin } = JSON.parse(readFileSync(join(promptfooDir, "package.json"), "utf8"));
const cli = join(promptfooDir, typeof bin === "string" ? bin : bin.promptfoo);

const result = spawnSync(process.execPath, [cli, ...args], {
  cwd: packageDir,
  stdio: "inherit",
  env: {
    ...process.env,
    PROMPTFOO_DISABLE_TELEMETRY: "1",
    PROMPTFOO_DISABLE_SHARING: "true",
    PROMPTFOO_DISABLE_UPDATE: "1",
    // Diffs are data, not Nunjucks templates: JSX such as style={{ … }} would break rendering.
    // Grader prompts (llm-rubric) are still rendered.
    PROMPTFOO_DISABLE_TEMPLATING: "true",
    PROMPTFOO_CONFIG_DIR: configDir,
    // Trust the OS certificate store too: a TLS-inspecting company proxy signs with its own root CA,
    // which Node's bundled store does not know (SELF_SIGNED_CERT_IN_CHAIN). Never disable verification instead.
    NODE_OPTIONS: [process.env.NODE_OPTIONS, "--use-system-ca"].filter(Boolean).join(" "),
  },
});

if (result.error) {
  console.error(`promptfoo failed to start: ${result.error.message}`);
  process.exit(1);
}
if (result.status === 100) {
  console.error("promptfoo: some assertions failed (exit 100) - this is an eval result, not a crash.");
}
process.exit(result.status ?? 1);
