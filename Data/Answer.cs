namespace rewise.Data;

// One scored answer to a question of a test. The (test, question) pair must be one of the test's
// frozen questions: the foreign key targets test_session_questions, so the database rejects any other.
public sealed class Answer : IAccountOwned
{
    public Guid Id { get; set; }

    public Guid AccountId { get; set; }

    public Guid TestSessionId { get; set; }

    public Guid QuestionId { get; set; }

    // Index into the question's options, 0-3.
    public int SelectedOptionIndex { get; set; }

    // Computed against the question when the answer is saved.
    public bool IsCorrect { get; set; }

    // FR-008 and the CLAUDE.md rule: copied from TestSession.IsPostAdd when the answer is saved, never taken
    // from the request. Every query feeding question selection (FR-011) filters on is_post_add = false; the
    // distinction cannot be reconstructed later, so the column is not null and has no default.
    public bool IsPostAdd { get; set; }

    public DateTimeOffset AnsweredAt { get; set; }
}
