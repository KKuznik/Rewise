using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using rewise.Data;
using Xunit;

namespace rewise.Tests;

// Risk #6: no response that carries a question before it is answered carries its correct option. Every path that
// returns a test or a session goes through AnswerKeyShape, before any answer and after one: the article test's
// start (201) and resume (200), the session's start (201) and resume (200), and GET /api/tests/{id} of both.
// Bodies are read as raw JSON, never into a typed DTO, which would silently drop an extra field.
// Seeded questions at position p have correct option p % 4.
public sealed class AnswerKeyExposureTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    // Sessions:QuestionCount is the default 10; two seeded articles of 5 questions fill a session exactly.
    private const int SessionSize = 10;

    [Fact]
    public async Task An_article_test_reveals_no_key_on_start_resume_or_read_until_a_question_is_answered()
    {
        using var caller = await api.CreateCallerAsync();
        var article = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);

        Guid testId;
        Guid answeredId;
        using (var start = await caller.Client.PostAsync($"/api/articles/{article}/tests", content: null))
        {
            Assert.Equal(HttpStatusCode.Created, start.StatusCode);
            using var json = await ReadJsonAsync(start);
            AnswerKeyShape.AssertHidesUnansweredKeys(json.RootElement, new HashSet<Guid>());
            testId = json.RootElement.GetProperty("id").GetGuid();
            answeredId = json.RootElement.GetProperty("questions")[1].GetProperty("questionId").GetGuid();
        }

        using (var read = await caller.Client.GetAsync($"/api/tests/{testId}"))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            using var json = await ReadJsonAsync(read);
            AnswerKeyShape.AssertHidesUnansweredKeys(json.RootElement, new HashSet<Guid>());
        }

        await AnswerOneAsync(caller, testId, answeredId);
        var answered = new HashSet<Guid> { answeredId };

        using (var resume = await caller.Client.PostAsync($"/api/articles/{article}/tests", content: null))
        {
            Assert.Equal(HttpStatusCode.OK, resume.StatusCode);
            using var json = await ReadJsonAsync(resume);
            Assert.Equal(testId, json.RootElement.GetProperty("id").GetGuid());
            AnswerKeyShape.AssertHidesUnansweredKeys(json.RootElement, answered);
        }

        using (var read = await caller.Client.GetAsync($"/api/tests/{testId}"))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            using var json = await ReadJsonAsync(read);
            AnswerKeyShape.AssertHidesUnansweredKeys(json.RootElement, answered);
        }
    }

    [Fact]
    public async Task A_session_reveals_no_key_on_start_resume_or_read_until_a_question_is_answered()
    {
        using var caller = await api.CreateCallerAsync();
        await SeedQualifyingArticleAsync(caller);
        await SeedQualifyingArticleAsync(caller);

        Guid sessionId;
        Guid answeredId;
        using (var start = await caller.Client.PostAsync("/api/sessions", content: null))
        {
            Assert.Equal(HttpStatusCode.Created, start.StatusCode);
            using var json = await ReadJsonAsync(start);
            AnswerKeyShape.AssertHidesUnansweredKeys(json.RootElement, new HashSet<Guid>());
            Assert.Equal(SessionSize, json.RootElement.GetProperty("questions").GetArrayLength());
            sessionId = json.RootElement.GetProperty("id").GetGuid();
            answeredId = json.RootElement.GetProperty("questions")[0].GetProperty("questionId").GetGuid();
        }

        using (var read = await caller.Client.GetAsync($"/api/tests/{sessionId}"))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            using var json = await ReadJsonAsync(read);
            AnswerKeyShape.AssertHidesUnansweredKeys(json.RootElement, new HashSet<Guid>());
        }

        await AnswerOneAsync(caller, sessionId, answeredId);
        var answered = new HashSet<Guid> { answeredId };

        using (var resume = await caller.Client.PostAsync("/api/sessions", content: null))
        {
            Assert.Equal(HttpStatusCode.OK, resume.StatusCode);
            using var json = await ReadJsonAsync(resume);
            Assert.Equal(sessionId, json.RootElement.GetProperty("id").GetGuid());
            AnswerKeyShape.AssertHidesUnansweredKeys(json.RootElement, answered);
        }

        using (var read = await caller.Client.GetAsync($"/api/tests/{sessionId}"))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            using var json = await ReadJsonAsync(read);
            AnswerKeyShape.AssertHidesUnansweredKeys(json.RootElement, answered);
        }
    }

    // A Ready article with 5 questions and a completed post-add test: the article is in the session pool.
    private async Task SeedQualifyingArticleAsync(Caller caller)
    {
        var article = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        var at = DateTimeOffset.UtcNow;
        await api.SeedTestSessionAsync(caller.AccountId, article, isPostAdd: true, at, completedAt: at, correct: 5, incorrect: 0);
    }

    // Any option is a valid answer for this risk; the answer itself is what may reveal that question's key.
    private static async Task AnswerOneAsync(Caller caller, Guid testId, Guid questionId)
    {
        using var response = await caller.Client.PostAsJsonAsync(
            $"/api/tests/{testId}/answers", new { questionId, selectedOptionIndex = 0 });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonDocument>()
        ?? throw new InvalidOperationException("The response carried no body.");
}
