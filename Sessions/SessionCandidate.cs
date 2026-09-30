namespace rewise.Sessions;

// One pool question with its answer history, as the selector sees it (FR-011).
// "Counted" means is_post_add = false: answers from the test taken right after adding an article never enter the
// signal (FR-008). LastAnsweredAt is null exactly when CountedAnswers is 0.
public sealed record SessionCandidate(
    Guid QuestionId,
    int CountedAnswers,
    int CountedIncorrect,
    DateTimeOffset? LastAnsweredAt,
    bool LastAnswerIncorrect);
