// Entry point bundled to dist/review.js: env + diff file in, review JSON on stdout, diagnostics on stderr, exit 1 on
// any failure (input, API, schema).
import { createOpenAI } from "@ai-sdk/openai";
import { readInput, truncateDiff } from "./input.js";
import { redact } from "./redact.js";
import { runReview } from "./review.js";

let apiKey: string | undefined;
try {
  const input = readInput();
  apiKey = input.apiKey;
  const { diff, omittedFiles } = truncateDiff(input.diff, input.maxDiffChars);
  if (omittedFiles.length) console.error(`ai-reviewer: diff truncated, not reviewed in full: ${omittedFiles.join(", ")}`);
  const review = await runReview({
    model: createOpenAI({ apiKey: input.apiKey })(input.model),
    title: input.title,
    body: input.body,
    diff,
    omittedFiles,
  });
  process.stdout.write(`${JSON.stringify(review, null, 2)}\n`);
} catch (error) {
  const message = error instanceof Error ? `${error.name}: ${error.message}` : String(error);
  console.error(`ai-reviewer: ${redact(message, apiKey)}`);
  process.exitCode = 1;
}
