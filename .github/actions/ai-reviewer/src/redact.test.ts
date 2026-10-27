import { describe, expect, it } from "vitest";
import { redact } from "./redact.js";

describe("redact", () => {
  const key = "sk-proj-not-a-real-key_0123456789abcdef";

  it("removes the configured key wherever it appears", () => {
    const out = redact(`Incorrect API key provided: ${key}. Retry with ${key}.`, key);
    expect(out).not.toContain(key);
    expect(out).not.toContain("0123456789abcdef");
  });

  it("removes any other sk- token, also without a configured key", () => {
    const out = redact("Incorrect API key provided: sk-abc123XYZ_-rest of message");
    expect(out).toBe("Incorrect API key provided: sk-*** of message");
  });

  it("leaves a message without a key unchanged", () => {
    expect(redact("upstream down", key)).toBe("upstream down");
  });
});
