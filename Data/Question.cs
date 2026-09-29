namespace rewise.Data;

// One generated single-choice question (FR-007) of an article.
public sealed class Question : IAccountOwned
{
    public Guid Id { get; set; }

    public Guid AccountId { get; set; }

    public Guid ArticleId { get; set; }

    // Order within the article; unique per article.
    public int Position { get; set; }

    public required string Text { get; set; }

    // Always four options; stored as a Postgres text[].
    public required List<string> Options { get; set; }

    // Index into Options, 0-3.
    public int CorrectOptionIndex { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
