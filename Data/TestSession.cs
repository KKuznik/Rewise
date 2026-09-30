namespace rewise.Data;

// One test: today a test of one article (FR-008); later (S-05) a cross-library session, with no article.
// Carries the post-add decision, which every answer of the test copies at write time.
public sealed class TestSession : IAccountOwned
{
    public Guid Id { get; set; }

    public Guid AccountId { get; set; }

    // The article under test; null for a cross-library session.
    public Guid? ArticleId { get; set; }

    // The test taken right after adding the article (FR-008): measures short-term memory,
    // so its answers never feed question selection (FR-011). At most one per article.
    public bool IsPostAdd { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    // Touched by every answer, so two concurrent answers to one test conflict on Version.
    public DateTimeOffset UpdatedAt { get; set; }

    // Set with the last answer; at most one unfinished test per article.
    public DateTimeOffset? CompletedAt { get; set; }

    // Postgres xmin as an optimistic concurrency token: two last answers saved at once cannot both complete the test.
    public uint Version { get; set; }
}
