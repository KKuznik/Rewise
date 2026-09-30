namespace rewise.Generation;

// A pure check of the model's output. Rejects a set outside [minQuestions, maxQuestions], a question with empty text,
// a question without exactly four distinct non-empty options, or with the correct index outside 0-3.
// A valid set comes back trimmed, with each question's options shuffled (the correct index follows its option),
// so the model's habit of putting the right answer first does not leak into the quiz.
public static class QuestionSetValidator
{
    public const int OptionCount = 4;

    public static IReadOnlyList<GeneratedQuestion> Validate(
        IReadOnlyList<GeneratedQuestion>? questions, int minQuestions, int maxQuestions, Random random)
    {
        if (questions is null || questions.Count < minQuestions || questions.Count > maxQuestions)
        {
            throw Invalid($"Expected {minQuestions}-{maxQuestions} questions, got {questions?.Count ?? 0}.");
        }

        var result = new List<GeneratedQuestion>(questions.Count);
        for (var i = 0; i < questions.Count; i++)
        {
            result.Add(Shuffle(Check(questions[i], i + 1), random));
        }
        return result;
    }

    private static GeneratedQuestion Check(GeneratedQuestion? question, int number)
    {
        if (question is null || string.IsNullOrWhiteSpace(question.Text))
        {
            throw Invalid($"Question {number} has no text.");
        }

        if (question.Options is null || question.Options.Count != OptionCount)
        {
            throw Invalid($"Question {number} must have exactly {OptionCount} options.");
        }

        var options = new List<string>(OptionCount);
        foreach (var option in question.Options)
        {
            if (string.IsNullOrWhiteSpace(option))
            {
                throw Invalid($"Question {number} has an empty option.");
            }
            options.Add(option.Trim());
        }

        if (options.Distinct(StringComparer.OrdinalIgnoreCase).Count() != OptionCount)
        {
            throw Invalid($"Question {number} has duplicate options.");
        }

        if (question.CorrectOptionIndex is < 0 or >= OptionCount)
        {
            throw Invalid($"Question {number} has a correct option index outside 0-{OptionCount - 1}.");
        }

        return new GeneratedQuestion(question.Text.Trim(), options, question.CorrectOptionIndex);
    }

    // Fisher-Yates over the option indexes; the new correct index is wherever the original correct option landed.
    private static GeneratedQuestion Shuffle(GeneratedQuestion question, Random random)
    {
        var order = Enumerable.Range(0, question.Options.Count).ToArray();
        for (var i = order.Length - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }

        var options = order.Select(index => question.Options[index]).ToList();
        return new GeneratedQuestion(question.Text, options, Array.IndexOf(order, question.CorrectOptionIndex));
    }

    // The message names counts and positions only, never question text, so it is safe to log.
    private static QuestionGenerationException Invalid(string message) =>
        new(QuestionGenerationErrorCategory.InvalidOutput, message);
}
