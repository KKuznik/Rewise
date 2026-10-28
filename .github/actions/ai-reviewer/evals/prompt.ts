import type { PromptFunctionContext } from "promptfoo";
import { buildUserPrompt } from "../src/review.js";

// promptfoo needs a prompt; the provider ignores it (runReview builds its own), so this only shows
// the real user message in the results view - from the same function, not a copy.
export const userPrompt = ({ vars }: Pick<PromptFunctionContext, "vars">) =>
  buildUserPrompt({ title: String(vars.title ?? ""), body: String(vars.body ?? ""), diff: String(vars.diff ?? "") });
