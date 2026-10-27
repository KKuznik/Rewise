import { mkdtempSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { describe, expect, it } from "vitest";
import { InputError, readInput, truncateDiff } from "./input.js";

const file = (path: string, lines: number) =>
  `diff --git a/${path} b/${path}\n--- a/${path}\n+++ b/${path}\n@@ -0,0 +1,${lines} @@\n` +
  Array.from({ length: lines }, (_, i) => `+line ${i}\n`).join("");

describe("truncateDiff", () => {
  it("returns a diff under the limit unchanged", () => {
    const diff = file("a.ts", 3) + file("b.ts", 3);
    expect(truncateDiff(diff, 10_000)).toEqual({ diff, omittedFiles: [] });
  });

  it("cuts at a file boundary and lists the omitted files", () => {
    const a = file("src/a.ts", 5);
    const diff = a + file("src/b.ts", 50) + file("src/c.ts", 2);
    const result = truncateDiff(diff, a.length + 10);
    expect(result.diff).toBe(a);
    expect(result.omittedFiles).toEqual(["src/b.ts", "src/c.ts"]);
  });

  it("keeps the head of a first file larger than the limit and lists it as omitted", () => {
    const big = file("big.ts", 100);
    const result = truncateDiff(big + file("small.ts", 1), 200);
    expect(result.diff.length).toBeLessThanOrEqual(200);
    expect(result.diff.startsWith("diff --git a/big.ts b/big.ts\n")).toBe(true);
    expect(result.diff.endsWith("\n")).toBe(true);
    expect(result.omittedFiles).toEqual(["big.ts", "small.ts"]);
  });

  it("rejects an empty diff", () => {
    expect(() => truncateDiff("  \n", 100)).toThrow(InputError);
  });
});

describe("readInput", () => {
  const secret = "sk-test-not-a-real-key-1234567890";
  const dir = mkdtempSync(join(tmpdir(), "ai-reviewer-"));
  const diffFile = join(dir, "pr.diff");
  writeFileSync(diffFile, file("a.ts", 1));
  const env = (overrides: Record<string, string | undefined> = {}): NodeJS.ProcessEnv => ({
    AI_REVIEW_API_KEY: secret,
    PR_TITLE: "Add a thing",
    DIFF_FILE: diffFile,
    ...overrides,
  });
  const failure = (e: NodeJS.ProcessEnv) => {
    try {
      readInput(e);
    } catch (error) {
      return error as Error;
    }
    throw new Error("readInput did not throw");
  };

  it("reads a minimal environment with defaults and no PR_BODY", () => {
    expect(readInput(env())).toEqual({
      apiKey: secret,
      title: "Add a thing",
      body: "",
      diff: file("a.ts", 1),
      model: "gpt-4o-mini",
      maxDiffChars: 200_000,
    });
  });

  it("fails on a missing AI_REVIEW_API_KEY", () => {
    const error = failure(env({ AI_REVIEW_API_KEY: "" }));
    expect(error).toBeInstanceOf(InputError);
    expect(error.message).toContain("AI_REVIEW_API_KEY");
  });

  it.each([
    ["PR_TITLE", { PR_TITLE: undefined }],
    ["DIFF_FILE", { DIFF_FILE: undefined }],
    ["DIFF_FILE", { DIFF_FILE: join(dir, "missing.diff") }],
  ])("fails on a missing or invalid %s without the key in the message", (name, overrides) => {
    const error = failure(env(overrides));
    expect(error).toBeInstanceOf(InputError);
    expect(error.message).toContain(name);
    expect(error.message).not.toContain(secret);
  });

  it.each(["0", "-5", "abc", "1.5"])("rejects MAX_DIFF_CHARS=%s", (value) => {
    const error = failure(env({ MAX_DIFF_CHARS: value }));
    expect(error).toBeInstanceOf(InputError);
    expect(error.message).toContain("MAX_DIFF_CHARS");
  });

  it("honours REVIEW_MODEL and MAX_DIFF_CHARS", () => {
    const input = readInput(env({ REVIEW_MODEL: "gpt-4.1", MAX_DIFF_CHARS: "5000", PR_BODY: "Why" }));
    expect(input).toMatchObject({ model: "gpt-4.1", maxDiffChars: 5000, body: "Why" });
  });
});
