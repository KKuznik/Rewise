using System.Text.Json;
using Xunit;

namespace rewise.Tests;

// The only shape in which a test or a cross-library session may leave the server (risk #6): the correct option of a
// question appears only inside its answer, once it has one. An allowlist on purpose, not a check for one field name:
// any new key in the payload fails here and needs a conscious change of this file.
public static class AnswerKeyShape
{
    private static readonly string[] TestKeys =
        ["id", "articleId", "articleTitle", "isPostAdd", "startedAt", "completedAt", "correctCount", "incorrectCount", "questions"];

    private static readonly string[] QuestionKeys = ["questionId", "position", "text", "options", "answer"];

    private static readonly string[] AnswerKeys = ["selectedOptionIndex", "isCorrect", "correctOptionIndex"];

    public static void AssertHidesUnansweredKeys(JsonElement test, IReadOnlySet<Guid> answeredQuestionIds)
    {
        ArgumentNullException.ThrowIfNull(answeredQuestionIds);

        AssertKeys(TestKeys, test, "test");
        var questions = test.GetProperty("questions").EnumerateArray().ToList();
        Assert.NotEmpty(questions);

        var answered = 0;
        foreach (var question in questions)
        {
            AssertKeys(QuestionKeys, question, "question");
            Assert.All(question.GetProperty("options").EnumerateArray(), o => Assert.Equal(JsonValueKind.String, o.ValueKind));

            var id = question.GetProperty("questionId").GetGuid();
            var answer = question.GetProperty("answer");
            if (answeredQuestionIds.Contains(id))
            {
                AssertKeys(AnswerKeys, answer, $"answer of question {id}");
                answered++;
            }
            else
            {
                Assert.Equal(JsonValueKind.Null, answer.ValueKind);
            }
        }

        Assert.Equal(answeredQuestionIds.Count, answered);
        Assert.Equal(answered, test.GetProperty("correctCount").GetInt32() + test.GetProperty("incorrectCount").GetInt32());
    }

    private static void AssertKeys(string[] expected, JsonElement element, string what)
    {
        Assert.True(element.ValueKind == JsonValueKind.Object, $"The {what} is {element.ValueKind}, not an object.");
        Assert.Equal(expected.Order(), element.EnumerateObject().Select(p => p.Name).Order());
    }
}
