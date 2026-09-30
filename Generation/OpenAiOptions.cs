using System.ComponentModel.DataAnnotations;

namespace rewise.Generation;

// The OpenAI connection for FR-007, bound from the "OpenAI" section and validated at startup.
// ApiKey is a secret: dotnet user-secrets locally, a Container Apps secret later; never a file in the repository.
public sealed class OpenAiOptions
{
    public const string SectionName = "OpenAI";

    [Required(ErrorMessage =
        "'OpenAI:ApiKey' is not set. Locally, run: dotnet user-secrets set \"OpenAI:ApiKey\" \"<key>\"")]
    public string? ApiKey { get; set; }

    // Not a secret; set in appsettings.json.
    [Required(ErrorMessage = "'OpenAI:Model' is not set (appsettings.json, e.g. \"gpt-4o-mini\").")]
    public string? Model { get; set; }

    // Per model call; generation has no hard time limit for the user, but one call must not hang forever.
    [Range(1, 3600)]
    public int TimeoutSeconds { get; set; } = 120;
}
