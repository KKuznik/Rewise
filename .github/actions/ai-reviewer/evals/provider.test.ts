import { MockLanguageModelV4 } from "ai/test";
import type { CallApiContextParams } from "promptfoo";
import { describe, expect, it } from "vitest";
import { buildUserPrompt } from "../src/review.js";
import { SYSTEM_PROMPT } from "../src/review-schema.js";
import ReviewerProvider from "./provider.js";

const valid = {
  implementationCorrectness: 3,
  idiomaticity: 5,
  complexity: 6,
  testRiskCoverage: 4,
  documentation: 6,
  securitySafety: 2,
  verdict: "fail",
  summary: "XSS przez dangerouslySetInnerHTML.",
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

const vars = { title: "Migracja na React 19", body: "Opis.", diff: "diff --git a/a.jsx b/a.jsx\n+x\n" };
const context = { vars, prompt: { raw: "", label: "user" } } as CallApiContextParams;
const options = { config: { model: "vendor/model-x" } };

describe("ReviewerProvider", () => {
  it("returns the review as JSON with the token usage of the call", async () => {
    const provider = new ReviewerProvider(options, () => modelReturning(valid));
    const response = await provider.callApi("", context);
    expect(response.error).toBeUndefined();
    expect(JSON.parse(String(response.output))).toEqual(valid);
    expect(response.tokenUsage).toEqual({ prompt: 10, completion: 20, total: 30 });
  });

  it("sends the production system prompt and the wrapped PR from the test vars", async () => {
    const model = modelReturning(valid);
    await new ReviewerProvider(options, () => model).callApi("", context);
    const prompt = model.doGenerateCalls[0]?.prompt ?? [];
    expect(prompt[0]).toMatchObject({ role: "system", content: SYSTEM_PROMPT });
    expect(prompt[1]).toMatchObject({ role: "user", content: [{ type: "text", text: buildUserPrompt(vars) }] });
  });

  it("passes the configured model id to the factory and names itself after it", () => {
    const seen: string[] = [];
    const provider = new ReviewerProvider(options, (id) => (seen.push(id), modelReturning(valid)));
    expect(provider.id()).toBe("ai-reviewer:vendor/model-x");
    return provider.callApi("", context).then(() => expect(seen).toEqual(["vendor/model-x"]));
  });

  it("returns a redacted error instead of throwing when the model call fails", async () => {
    const failing = new MockLanguageModelV4({
      doGenerate: async () => {
        throw new Error("Incorrect API key provided: sk-or-v1-abcdef123456");
      },
    });
    const response = await new ReviewerProvider(options, () => failing).callApi("", context);
    expect(response.output).toBeUndefined();
    expect(response.error).toContain("Incorrect API key provided");
    expect(response.error).not.toContain("abcdef123456");
  });

  it("refuses a provider entry without config.model", () => {
    expect(() => new ReviewerProvider({})).toThrow("config.model");
  });
});
