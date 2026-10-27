// Provider errors can quote the key (OpenAI's "Incorrect API key provided: sk-..."), so scrub before printing.
export const redact = (text: string, apiKey?: string) =>
  (apiKey ? text.split(apiKey).join("***") : text).replace(/sk-[A-Za-z0-9_*-]{4,}/g, "sk-***");
