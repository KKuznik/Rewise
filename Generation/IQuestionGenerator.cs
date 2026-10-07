namespace rewise.Generation;

// The only point of contact with the model (FR-007). Implementations throw QuestionGenerationException
// for every failure the worker should know about; the result is checked by QuestionSetValidator.
public interface IQuestionGenerator
{
    // Whether generation needs the article owner's own model key (BYOK). The settings screen shows it as "required".
    bool RequiresApiKey { get; }

    Task<IReadOnlyList<GeneratedQuestion>> GenerateAsync(string title, string content, CancellationToken ct);
}

// Decides what the worker does next: Transient and InvalidOutput are retried once, Permanent is not.
public enum QuestionGenerationErrorCategory
{
    // Rate limit, server error, timeout, network: the same request may succeed later.
    Transient,

    // The model answered, but not with a usable question set (bad JSON, wrong counts, duplicate options).
    InvalidOutput,

    // The request itself is rejected (bad key, no access, bad request): retrying cannot help.
    Permanent,
}

// Carries a category and the cause. The message never holds article content or model output: only statuses,
// allow-listed error codes, counts, limits and type names, so it is safe to log. The inner exception is not:
// its message can quote the provider's own error text (e.g. a fragment of the key), so it is never logged.
public sealed class QuestionGenerationException(QuestionGenerationErrorCategory category, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public QuestionGenerationErrorCategory Category { get; } = category;
}
