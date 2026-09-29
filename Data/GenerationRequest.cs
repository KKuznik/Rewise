namespace rewise.Data;

// A log entry for every generation request, an add or a manual retry; the daily per-account limit counts these.
public sealed class GenerationRequest : IAccountOwned
{
    public Guid Id { get; set; }

    public Guid AccountId { get; set; }

    public Guid ArticleId { get; set; }

    public GenerationRequestKind Kind { get; set; }

    public DateTimeOffset RequestedAt { get; set; }
}

// Stored as a string.
public enum GenerationRequestKind
{
    Add,
    Retry,
}
