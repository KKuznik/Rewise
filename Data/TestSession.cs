namespace rewise.Data;

// One test: a test of one article (FR-008), or a cross-library session (FR-009, S-05) with no article.
// Carries the post-add decision, which every answer of the test copies at write time.
public sealed class TestSession : IAccountOwned
{
    public Guid Id { get; set; }

    public Guid AccountId { get; set; }

    // The article under test; null for a cross-library session.
    public Guid? ArticleId { get; set; }

    // The test taken right after adding the article (FR-008): measures short-term memory,
    // so its answers never feed question selection (FR-011). At most one per article; always false for a
    // cross-library session (check constraint ck_test_sessions_session_not_post_add).
    public bool IsPostAdd { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    // Touched by every answer, so two concurrent answers to one test conflict on Version.
    public DateTimeOffset UpdatedAt { get; set; }

    // Set with the last answer; at most one unfinished test per article and one unfinished session per account.
    public DateTimeOffset? CompletedAt { get; set; }

    // Postgres xmin as an optimistic concurrency token: two last answers saved at once cannot both complete the test.
    public uint Version { get; set; }
}
