namespace rewise.Generation;

// One single-choice question as the model returned it, before validation; after QuestionSetValidator,
// exactly four distinct non-empty options with CorrectOptionIndex in 0-3.
public sealed record GeneratedQuestion(string Text, IReadOnlyList<string> Options, int CorrectOptionIndex);
