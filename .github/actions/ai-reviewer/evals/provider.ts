import { createOpenAI } from "@ai-sdk/openai";
import { wrapLanguageModel } from "ai";
import type { ApiProvider, CallApiContextParams, ProviderOptions, ProviderResponse } from "promptfoo";
import { redact } from "../src/redact.js";
import { runReview } from "../src/review.js";

type BaseModel = Parameters<typeof wrapLanguageModel>[0]["model"];
type CreateModel = (modelId: string) => BaseModel;

// OpenRouter speaks Chat Completions; the provider's default call would build a Responses API model.
const openRouterModel: CreateModel = (modelId) =>
  createOpenAI({ baseURL: "https://openrouter.ai/api/v1", apiKey: process.env.OPENROUTER_API_KEY }).chat(modelId);

// One file for every model in promptfooconfig.yaml: config.model picks the OpenRouter model, and the
// review runs through the production runReview, so the eval measures the same prompt, schema and clamp as CI.
export default class ReviewerProvider implements ApiProvider {
  private readonly model: string;

  constructor(options: ProviderOptions, private readonly createModel: CreateModel = openRouterModel) {
    const model: unknown = options.config?.model;
    if (typeof model !== "string" || !model) throw new Error("ai-reviewer provider needs config.model");
    this.model = model;
  }

  id() {
    return `ai-reviewer:${this.model}`;
  }

  async callApi(_prompt: string, context?: CallApiContextParams): Promise<ProviderResponse> {
    const usage = { prompt: 0, completion: 0 };
    try {
      // runReview returns no usage; count it per model call (a retry is a second paid call).
      const model = wrapLanguageModel({
        model: this.createModel(this.model),
        middleware: {
          wrapGenerate: async ({ doGenerate }) => {
            const result = await doGenerate();
            usage.prompt += result.usage.inputTokens.total ?? 0;
            usage.completion += result.usage.outputTokens.total ?? 0;
            return result;
          },
        },
      });
      const vars = context?.vars ?? {};
      const review = await runReview({
        model,
        title: String(vars.title ?? ""),
        body: String(vars.body ?? ""),
        diff: String(vars.diff ?? ""),
        omittedFiles: [],
      });
      return {
        output: JSON.stringify(review),
        tokenUsage: { ...usage, total: usage.prompt + usage.completion },
      };
    } catch (error) {
      const text = error instanceof Error ? `${error.name}: ${error.message}` : String(error);
      return { error: redact(text, process.env.OPENROUTER_API_KEY) };
    }
  }
}
