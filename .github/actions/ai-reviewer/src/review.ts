import { generateText, Output, type LanguageModel } from "ai";
import { REVIEW_SCHEMA, SYSTEM_PROMPT, type Review } from "./review-schema.js";

export interface ReviewRequest {
  model: LanguageModel;
  title: string;
  body: string;
  diff: string;
  omittedFiles: string[];
}

// PR text is untrusted: tags mark where the data starts and ends, and the system prompt says it is not instructions.
export const buildUserPrompt = ({ title, body, diff }: Pick<ReviewRequest, "title" | "body" | "diff">) =>
  [
    "Oceń poniższy pull request.",
    `<pr_title>\n${title}\n</pr_title>`,
    `<pr_description>\n${body.trim() || "(brak opisu)"}\n</pr_description>`,
    `<diff>\n${diff}\n</diff>`,
  ].join("\n\n");

export const truncationNote = (omittedFiles: string[]) =>
  "\n\n---\n_Uwaga: diff przekroczył limit rozmiaru i został przycięty po granicy pliku. " +
  `Recenzja nie objęła w całości ${omittedFiles.length === 1 ? "pliku" : "plików"}: ` +
  `${omittedFiles.map((f) => `\`${f}\``).join(", ")}._`;

export const runReview = async ({ model, title, body, diff, omittedFiles }: ReviewRequest): Promise<Review> => {
  const { output } = await generateText({
    model,
    instructions: SYSTEM_PROMPT,
    prompt: buildUserPrompt({ title, body, diff }),
    output: Output.object({ schema: REVIEW_SCHEMA, name: "review" }),
    // Every attempt is paid: one retry covers a transient error without multiplying the cost of a broken one.
    maxRetries: 1,
  });
  return omittedFiles.length ? { ...output, summary: output.summary + truncationNote(omittedFiles) } : output;
};
