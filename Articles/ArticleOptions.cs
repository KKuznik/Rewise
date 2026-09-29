using System.ComponentModel.DataAnnotations;

namespace rewise.Articles;

// Limits for pasted articles (FR-004) and generation requests (FR-007), bound from the "Articles" section.
// Validated at startup, so a bad value stops the app instead of surfacing at the first request.
public sealed class ArticleOptions : IValidatableObject
{
    public const string SectionName = "Articles";

    // Content length after Trim, in characters.
    [Range(1, int.MaxValue)]
    public int MinContentLength { get; set; } = 500;

    [Range(1, int.MaxValue)]
    public int MaxContentLength { get; set; } = 60_000;

    // The articles.title column is varchar(200), so the limit cannot go above it.
    [Range(1, 200)]
    public int MaxTitleLength { get; set; } = 200;

    // Generation requests (adds and retries) per account in any 24 hours; caps model cost under open registration.
    [Range(1, int.MaxValue)]
    public int DailyGenerationLimit { get; set; } = 20;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MinContentLength > MaxContentLength)
        {
            yield return new ValidationResult(
                $"{nameof(MinContentLength)} ({MinContentLength}) must not exceed {nameof(MaxContentLength)} ({MaxContentLength}).",
                [nameof(MinContentLength), nameof(MaxContentLength)]);
        }
    }
}
