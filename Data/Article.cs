namespace rewise.Data;

// A pasted article (FR-004) and the state of generating its questions (FR-007).
// Saved before the model is called, so a failed generation never loses the text (PRD guardrail).
public sealed class Article : IAccountOwned
{
    public Guid Id { get; set; }

    public Guid AccountId { get; set; }

    public required string Title { get; set; }

    public required string Content { get; set; }

    public GenerationStatus GenerationStatus { get; set; }

    // Attempts within the current request (add or manual retry); reset when a new request starts.
    public int GenerationAttempts { get; set; }

    // When the current attempt started; lets a stale Generating job be picked up again.
    public DateTimeOffset? GenerationStartedAt { get; set; }

    // An error category, never a raw model response or exception message.
    public string? GenerationError { get; set; }

    // When the article was excluded from the cross-library draw (FR-006); null means it is in the draw.
    // Excluding deletes nothing: its questions and answer history stay and feed the draw again once it is included.
    public DateTimeOffset? ExcludedFromDrawAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public List<Question> Questions { get; set; } = [];

    // Postgres xmin as an optimistic concurrency token: two generation workers (or a worker and a manual retry)
    // that load the same article cannot both save it; the second gets DbUpdateConcurrencyException.
    public uint Version { get; set; }
}

// Stored as a string, so the column reads the same in the database as in code.
public enum GenerationStatus
{
    Queued,
    Generating,
    Ready,
    Failed,
}
