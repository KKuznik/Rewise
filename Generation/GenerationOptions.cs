using System.ComponentModel.DataAnnotations;

namespace rewise.Generation;

// The generation worker and the validation of its output, bound from the "Generation" section; validated at startup.
public sealed class GenerationOptions : IValidatableObject
{
    public const string SectionName = "Generation";

    public const string OpenAiGenerator = "OpenAI";

    public const string SampleGenerator = "Sample";

    // "OpenAI" (default) or "Sample": fixed questions for local work without a model key, Development only.
    // Program.cs reads it before Build() to pick the IQuestionGenerator registration.
    [RegularExpression("^(?i:OpenAI|Sample)$", ErrorMessage = "'Generation:Generator' must be 'OpenAI' or 'Sample'.")]
    public string Generator { get; set; } = OpenAiGenerator;

    // Off in the tests, which call GenerationProcessor directly. One worker instance is a local-phase assumption.
    public bool WorkerEnabled { get; set; } = true;

    // How long the worker waits when the queue is empty.
    [Range(1, 3600)]
    public int PollIntervalSeconds { get; set; } = 2;

    // A Generating article older than this is taken to be abandoned (e.g. the API restarted) and is picked up again.
    [Range(1, 1440)]
    public int LeaseMinutes { get; set; } = 10;

    // How long a re-queued article waits before the automatic retry (after a Transient/InvalidOutput failure).
    [Range(0, 3600)]
    public int RetryDelaySeconds { get; set; } = 30;

    [Range(1, 100)]
    public int MinQuestions { get; set; } = 5;

    [Range(1, 100)]
    public int MaxQuestions { get; set; } = 10;

    // Model calls per generation request: the first attempt plus automatic retries of Transient/InvalidOutput failures.
    [Range(1, 10)]
    public int MaxAttempts { get; set; } = 2;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MinQuestions > MaxQuestions)
        {
            yield return new ValidationResult(
                $"{nameof(MinQuestions)} ({MinQuestions}) must not exceed {nameof(MaxQuestions)} ({MaxQuestions}).",
                [nameof(MinQuestions), nameof(MaxQuestions)]);
        }
    }
}
