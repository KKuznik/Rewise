import { MockLanguageModelV4 } from "ai/test";
import { describe, expect, it } from "vitest";
import { buildUserPrompt, runReview } from "./review.js";
import { SYSTEM_PROMPT } from "./review-schema.js";

const valid = {
  implementationCorrectness: 8,
  idiomaticity: 7,
  complexity: 9,
  testRiskCoverage: 6,
  documentation: 7,
  securitySafety: 9,
  verdict: "pass",
  summary: "Zmiana wygląda dobrze.",
};

const modelReturning = (payload: unknown) =>
  new MockLanguageModelV4({
    doGenerate: async () => ({
      content: [{ type: "text", text: JSON.stringify(payload) }],
      finishReason: { unified: "stop", raw: undefined },
      usage: {
        inputTokens: { total: 10, noCache: 10, cacheRead: undefined, cacheWrite: undefined },
        outputTokens: { total: 20, text: 20, reasoning: undefined },
      },
      warnings: [],
    }),
  });

const request = { title: "Add a thing", body: "Because.", diff: "diff --git a/a.ts b/a.ts\n+x\n", omittedFiles: [] };

describe("runReview", () => {
  it("returns a review that matches the schema", async () => {
    await expect(runReview({ ...request, model: modelReturning(valid) })).resolves.toEqual(valid);
  });

  it("sends the system prompt and the PR as the user message", async () => {
    const model = modelReturning(valid);
    await runReview({ ...request, model });
    const prompt = model.doGenerateCalls[0]?.prompt ?? [];
    expect(prompt[0]).toMatchObject({ role: "system", content: SYSTEM_PROMPT });
    expect(prompt[1]).toMatchObject({ role: "user", content: [{ type: "text", text: buildUserPrompt(request) }] });
  });

  it("clamps scores outside the 1-10 range", async () => {
    const payload = { ...valid, implementationCorrectness: 0, idiomaticity: 11, complexity: 7.6 };
    const review = await runReview({ ...request, model: modelReturning(payload) });
    expect(review).toMatchObject({ implementationCorrectness: 1, idiomaticity: 10, complexity: 8 });
  });

  it.each([
    ["without verdict", { ...valid, verdict: undefined }],
    ["with verdict maybe", { ...valid, verdict: "maybe" }],
  ])("throws on a response %s", async (_, payload) => {
    await expect(runReview({ ...request, model: modelReturning(payload) })).rejects.toThrow();
  });

  it("throws when the model call fails", async () => {
    const model = new MockLanguageModelV4({
      doGenerate: async () => {
        throw new Error("upstream down");
      },
    });
    await expect(runReview({ ...request, model })).rejects.toThrow("upstream down");
  });

  it("appends a note naming the omitted files when the diff was truncated", async () => {
    const review = await runReview({ ...request, model: modelReturning(valid), omittedFiles: ["src/b.ts", "c.md"] });
    expect(review.summary.startsWith(valid.summary)).toBe(true);
    expect(review.summary).toContain("przycięty");
    expect(review.summary).toContain("`src/b.ts`");
    expect(review.summary).toContain("`c.md`");
  });
});

describe("buildUserPrompt", () => {
  it("wraps the title, description and diff in delimiters", () => {
    const text = buildUserPrompt({ title: "T1", body: "B1", diff: "D1" });
    expect(text).toContain("<pr_title>\nT1\n</pr_title>");
    expect(text).toContain("<pr_description>\nB1\n</pr_description>");
    expect(text).toContain("<diff>\nD1\n</diff>");
  });

  it("marks a missing description explicitly", () => {
    expect(buildUserPrompt({ title: "T", body: " ", diff: "D" })).toContain("(brak opisu)");
  });
});
