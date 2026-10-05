using rewise.Generation;
using Xunit;

namespace rewise.Tests;

// The pure check of the model's output: counts, options, index, and the shuffle that keeps the right answer right.
[Trait("Category", "NoDocker")]
public sealed class QuestionSetValidatorTests
{
    private const int Min = 5;
    private const int Max = 10;

    [Theory]
    [InlineData(5)]
    [InlineData(10)]
    public void Set_at_the_count_limits_is_accepted(int count)
    {
        var result = Validate(FakeQuestionGenerator.ValidSet(count));

        Assert.Equal(count, result.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(11)]
    public void Set_outside_the_count_limits_is_invalid_output(int count)
    {
        AssertInvalid(FakeQuestionGenerator.ValidSet(count));
    }

    [Fact]
    public void Null_set_is_invalid_output()
    {
        AssertInvalid(null);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Question_with_empty_text_is_invalid_output(string text)
    {
        AssertInvalid(WithFirst(new GeneratedQuestion(text, ["A", "B", "C", "D"], 0)));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public void Question_without_exactly_four_options_is_invalid_output(int optionCount)
    {
        var options = Enumerable.Range(1, optionCount).Select(n => $"Option {n}").ToList();

        AssertInvalid(WithFirst(new GeneratedQuestion("Which?", options, 0)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Question_with_an_empty_option_is_invalid_output(string option)
    {
        AssertInvalid(WithFirst(new GeneratedQuestion("Which?", ["A", "B", option, "D"], 0)));
    }

    [Theory]
    [InlineData("B")]
    [InlineData(" b ")]
    public void Question_with_duplicate_options_is_invalid_output(string duplicate)
    {
        AssertInvalid(WithFirst(new GeneratedQuestion("Which?", ["A", "B", duplicate, "D"], 0)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    public void Question_with_the_correct_index_outside_0_to_3_is_invalid_output(int index)
    {
        AssertInvalid(WithFirst(new GeneratedQuestion("Which?", ["A", "B", "C", "D"], index)));
    }

    [Fact]
    public void Text_and_options_are_trimmed()
    {
        var result = Validate(WithFirst(new GeneratedQuestion("  Which?  ", [" A ", "B", "C", "D "], 0)));

        Assert.Equal("Which?", result[0].Text);
        Assert.Equal(["A", "B", "C", "D"], result[0].Options.Order());
    }

    [Fact]
    public void Shuffle_keeps_the_correct_answer_and_the_option_set()
    {
        var input = FakeQuestionGenerator.ValidSet(Max);

        for (var seed = 0; seed < 50; seed++)
        {
            var result = QuestionSetValidator.Validate(input, Min, Max, new Random(seed));

            for (var i = 0; i < input.Count; i++)
            {
                Assert.Equal(input[i].Text, result[i].Text);
                Assert.Equal(input[i].Options.Order(), result[i].Options.Order());
                Assert.Equal(input[i].Options[input[i].CorrectOptionIndex], result[i].Options[result[i].CorrectOptionIndex]);
            }
        }
    }

    [Fact]
    public void Shuffle_moves_the_correct_answer_away_from_where_the_model_put_it()
    {
        // ValidSet always puts the correct option first; over 50 seeds x 10 questions it must land elsewhere too.
        var positions = Enumerable.Range(0, 50)
            .SelectMany(seed => QuestionSetValidator.Validate(FakeQuestionGenerator.ValidSet(Max), Min, Max, new Random(seed)))
            .Select(q => q.CorrectOptionIndex)
            .Distinct()
            .Order();

        Assert.Equal([0, 1, 2, 3], positions);
    }

    private static IReadOnlyList<GeneratedQuestion> Validate(IReadOnlyList<GeneratedQuestion>? questions) =>
        QuestionSetValidator.Validate(questions, Min, Max, new Random(42));

    private static void AssertInvalid(IReadOnlyList<GeneratedQuestion>? questions)
    {
        var ex = Assert.Throws<QuestionGenerationException>(() => Validate(questions));
        Assert.Equal(QuestionGenerationErrorCategory.InvalidOutput, ex.Category);
    }

    // A valid minimum-size set whose first question is replaced.
    private static List<GeneratedQuestion> WithFirst(GeneratedQuestion question)
    {
        var set = FakeQuestionGenerator.ValidSet(Min).ToList();
        set[0] = question;
        return set;
    }
}
