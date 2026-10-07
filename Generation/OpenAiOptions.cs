using System.ComponentModel.DataAnnotations;

namespace rewise.Generation;

// The OpenAI connection for FR-007, bound from the "OpenAI" section and validated at startup.
// There is no key here on purpose: every account pays with its own key (Settings), so the app holds none of its own.
public sealed class OpenAiOptions
{
    public const string SectionName = "OpenAI";

    // Not a secret; set in appsettings.json.
    [Required(ErrorMessage = "'OpenAI:Model' is not set (appsettings.json, e.g. \"gpt-4o-mini\").")]
    public string? Model { get; set; }

    // Per model call; generation has no hard time limit for the user, but one call must not hang forever.
    [Range(1, 3600)]
    public int TimeoutSeconds { get; set; } = 120;
}
