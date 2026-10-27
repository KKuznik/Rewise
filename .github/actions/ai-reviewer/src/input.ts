import { existsSync, readFileSync } from "node:fs";

export class InputError extends Error {
  override name = "InputError";
}

export interface ReviewInput {
  apiKey: string;
  title: string;
  body: string;
  diff: string;
  model: string;
  maxDiffChars: number;
}

// Messages name the variable, never its value: the key must not reach the job log.
const required = (env: NodeJS.ProcessEnv, name: string) => {
  const value = env[name];
  if (!value?.trim()) throw new InputError(`Missing required environment variable ${name}.`);
  return value;
};

export const readInput = (env: NodeJS.ProcessEnv = process.env): ReviewInput => {
  const apiKey = required(env, "AI_REVIEW_API_KEY");
  const title = required(env, "PR_TITLE");
  const diffFile = required(env, "DIFF_FILE");
  if (!existsSync(diffFile)) throw new InputError(`DIFF_FILE does not exist: ${diffFile}`);
  const rawMax = env.MAX_DIFF_CHARS?.trim() || "200000";
  if (!/^\d+$/.test(rawMax) || Number(rawMax) <= 0)
    throw new InputError(`MAX_DIFF_CHARS must be a positive integer, got "${rawMax}".`);
  return {
    apiKey,
    title,
    body: env.PR_BODY ?? "",
    diff: readFileSync(diffFile, "utf8"),
    model: env.REVIEW_MODEL?.trim() || "gpt-4o-mini",
    maxDiffChars: Number(rawMax),
  };
};

const filePath = (chunk: string) => {
  const header = chunk.split("\n", 1)[0] ?? "";
  const m = /^diff --git a\/(.+) b\/(.+)$/.exec(header);
  return m?.[2] ?? (header.replace(/^diff --git /, "").trim() || "(diff)");
};

// Cuts the diff at a file boundary, so the model never sees half of a file it then judges as complete.
// When the first file alone exceeds the limit, its head (cut at a line end) is kept and the file is still listed as
// omitted: the review must not be empty, and the note tells the reader that file was not seen whole.
export const truncateDiff = (diff: string, maxChars: number): { diff: string; omittedFiles: string[] } => {
  if (!diff.trim()) throw new InputError("The diff is empty: nothing to review.");
  if (diff.length <= maxChars) return { diff, omittedFiles: [] };
  const starts = [...diff.matchAll(/^diff --git /gm)].map((m) => m.index).filter((i) => i > 0);
  const chunks = [0, ...starts].map((start, i, all) => diff.slice(start, all[i + 1]));
  let kept = "";
  let n = 0;
  while (n < chunks.length && kept.length + (chunks[n] ?? "").length <= maxChars) kept += chunks[n++];
  if (n > 0) return { diff: kept, omittedFiles: chunks.slice(n).map(filePath) };
  const head = diff.slice(0, maxChars);
  const cut = head.lastIndexOf("\n");
  return { diff: cut > 0 ? head.slice(0, cut + 1) : head, omittedFiles: chunks.map(filePath) };
};
