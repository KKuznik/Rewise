using System.ComponentModel.DataAnnotations;

namespace rewise.Sessions;

// The cross-library session (FR-009), bound from the "Sessions" section.
// Validated at startup, so a bad value stops the app instead of surfacing at the first request.
public sealed class CrossLibrarySessionOptions
{
    public const string SectionName = "Sessions";

    // Questions in one session, and also the entry threshold: a session starts only when the pool has at least
    // this many questions, so there is no second threshold value that could drift from the session size.
    [Range(1, 100)]
    public int QuestionCount { get; set; } = 10;
}
