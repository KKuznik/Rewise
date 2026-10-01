using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using rewise.Data;
using rewise.Sessions;
using Xunit;

namespace rewise.Tests;

// Pins the article test over HTTP (FR-008): start and resume, the post-add flag on tests and answers,
// the answer key staying on the server until a question is answered, scoring, completion and FR-003.
// Seeded questions at positions 1, 2, 3 have correct option indexes 1, 2, 3 (position % 4).
public sealed class TestSessionEndpointsTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task First_start_returns_201_with_a_post_add_test_of_all_questions_in_position_order()
    {
        using var caller = await api.CreateCallerAsync();
        var article = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [3, 1, 2]);

        using var response = await StartAsync(caller, article);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var test = await ReadTestAsync(response);
        Assert.Equal($"/api/tests/{test.Id}", response.Headers.Location?.OriginalString);
        Assert.True(test.IsPostAdd);
        Assert.Equal(article, test.ArticleId);
        Assert.Equal("Seeded", test.ArticleTitle);
        Assert.Null(test.CompletedAt);
        Assert.Equal([1, 2, 3], test.Questions.Select(q => q.Position));
        Assert.Equal(["Question 1", "Question 2", "Question 3"], test.Questions.Select(q => q.Text));
        Assert.All(test.Questions, q => Assert.Null(q.Answer));

        await using var db = api.CreateContext(caller.AccountId);
        var session = await db.TestSessions.SingleAsync();
        Assert.True(session.IsPostAdd);
        Assert.Equal(3, await db.TestSessionQuestions.CountAsync(q => q.TestSessionId == session.Id));
    }

    [Fact]
    public async Task Second_start_of_an_unfinished_test_returns_200_with_the_same_test()
    {
        using var caller = await api.CreateCallerAsync();
        var article = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);
        using var first = await StartAsync(caller, article);
        var created = await ReadTestAsync(first);

        using var second = await StartAsync(caller, article);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(created.Id, (await ReadTestAsync(second)).Id);
        await using var db = api.CreateContext(caller.AccountId);
        Assert.Equal(1, await db.TestSessions.CountAsync());
    }

    [Fact]
    public async Task Start_after_a_completed_test_creates_a_test_without_the_post_add_flag_and_its_answers_follow_it()
    {
        using var caller = await api.CreateCallerAsync();
        var article = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);
        using var firstStart = await StartAsync(caller, article);
        var first = await ReadTestAsync(firstStart);
        await AnswerAllAsync(caller, first);

        using var secondStart = await StartAsync(caller, article);

        Assert.Equal(HttpStatusCode.Created, secondStart.StatusCode);
        var second = await ReadTestAsync(secondStart);
        Assert.NotEqual(first.Id, second.Id);
        Assert.False(second.IsPostAdd);
        await AnswerAllAsync(caller, second);

        await using var db = api.CreateContext(caller.AccountId);
        var firstAnswers = await db.Answers.Where(a => a.TestSessionId == first.Id).ToListAsync();
        var secondAnswers = await db.Answers.Where(a => a.TestSessionId == second.Id).ToListAsync();
        Assert.Equal(3, firstAnswers.Count);
        Assert.Equal(3, secondAnswers.Count);
        Assert.All(firstAnswers, a => Assert.True(a.IsPostAdd));
        Assert.All(secondAnswers, a => Assert.False(a.IsPostAdd));
    }

    [Fact]
    public async Task An_excluded_article_can_be_tested_and_its_answers_are_counted_history()
    {
        // FR-006 excludes an article from the cross-library draw only; its own test still runs.
        using var caller = await api.CreateCallerAsync();
        var article = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3],
            excludedFromDrawAt: DateTimeOffset.UtcNow);
        var at = DateTimeOffset.UtcNow.AddDays(-1);
        await api.SeedTestSessionAsync(caller.AccountId, article, isPostAdd: true, at, completedAt: at, correct: 3, incorrect: 0);

        using var start = await StartAsync(caller, article);

        Assert.Equal(HttpStatusCode.Created, start.StatusCode);
        var test = await ReadTestAsync(start);
        Assert.False(test.IsPostAdd);
        await AnswerAllAsync(caller, test);

        await using var db = api.CreateContext(caller.AccountId);
        var answers = await db.Answers.Where(a => a.TestSessionId == test.Id).ToListAsync();
        Assert.Equal(3, answers.Count);
        Assert.All(answers, a => Assert.False(a.IsPostAdd));

        // Included again (as its owner, tracked), the article brings those answers into the pool's history.
        var saved = await db.Articles.SingleAsync(a => a.Id == article);
        saved.ExcludedFromDrawAt = null;
        await db.SaveChangesAsync();
        var candidates = await SessionPool.LoadAsync(db, CancellationToken.None);
        Assert.Equal(3, candidates.Count);
        Assert.All(candidates, c => Assert.Equal(1, c.CountedAnswers));
    }

    [Fact]
    public async Task An_interrupted_post_add_test_is_resumed_and_never_replaced_by_one_without_the_flag()
    {
        using var caller = await api.CreateCallerAsync();
        var article = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);
        using var start = await StartAsync(caller, article);
        var test = await ReadTestAsync(start);
        using (var answer = await AnswerAsync(caller, test.Id, test.Questions[0].QuestionId, 1))
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }

        using var resume = await StartAsync(caller, article);

        Assert.Equal(HttpStatusCode.OK, resume.StatusCode);
        var resumed = await ReadTestAsync(resume);
        Assert.Equal(test.Id, resumed.Id);
        Assert.True(resumed.IsPostAdd);
        Assert.NotNull(resumed.Questions[0].Answer);
        Assert.Null(resumed.Questions[1].Answer);

        await using var db = api.CreateContext(caller.AccountId);
        Assert.Equal([true], await db.TestSessions.Select(s => s.IsPostAdd).ToListAsync());
    }

    [Theory]
    [InlineData(GenerationStatus.Queued)]
    [InlineData(GenerationStatus.Generating)]
    [InlineData(GenerationStatus.Failed)]
    public async Task Start_of_an_article_that_is_not_ready_returns_409(GenerationStatus status)
    {
        using var caller = await api.CreateCallerAsync();
        var article = await api.SeedArticleAsync(caller.AccountId, status, questionPositions: [1, 2]);

        using var response = await StartAsync(caller, article);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await using var db = api.CreateContext(caller.AccountId);
        Assert.False(await db.TestSessions.AnyAsync());
    }

    [Fact]
    public async Task Start_of_a_ready_article_without_questions_returns_409_and_blocks_nothing()
    {
        using var caller = await api.CreateCallerAsync();
        var article = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: []);

        using var response = await StartAsync(caller, article);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await using var db = api.CreateContext(caller.AccountId);
        Assert.False(await db.TestSessions.AnyAsync());
    }

    [Fact]
    public async Task Another_accounts_article_and_test_return_404_for_start_read_and_answer()
    {
        using var owner = await api.CreateCallerAsync();
        using var other = await api.CreateCallerAsync();
        var article = await api.SeedArticleAsync(owner.AccountId, GenerationStatus.Ready, questionPositions: [1, 2]);
        using var start = await StartAsync(owner, article);
        var test = await ReadTestAsync(start);

        using var foreignStart = await StartAsync(other, article);
        using var missingStart = await StartAsync(other, Guid.NewGuid());
        using var foreignRead = await other.Client.GetAsync($"/api/tests/{test.Id}");
        using var missingRead = await other.Client.GetAsync($"/api/tests/{Guid.NewGuid()}");
        using var foreignAnswer = await AnswerAsync(other, test.Id, test.Questions[0].QuestionId, 1);

        Assert.Equal(HttpStatusCode.NotFound, foreignStart.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missingStart.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignRead.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missingRead.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignAnswer.StatusCode);

        await using var asOwner = api.CreateContext(owner.AccountId);
        Assert.Equal(1, await asOwner.TestSessions.CountAsync());
        Assert.False(await asOwner.Answers.AnyAsync());
        await using var asOther = api.CreateContext(other.AccountId);
        Assert.False(await asOther.TestSessions.AnyAsync());
    }

    [Fact]
    public async Task Test_state_reveals_the_correct_option_only_for_answered_questions()
    {
        using var caller = await api.CreateCallerAsync();
        var article = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);
        using var start = await StartAsync(caller, article);
        var test = await ReadTestAsync(start);

        using var before = await ReadJsonAsync(caller, $"/api/tests/{test.Id}");
        Assert.All(before.RootElement.GetProperty("questions").EnumerateArray(), q =>
        {
            Assert.False(q.TryGetProperty("correctOptionIndex", out _));
            Assert.Equal(JsonValueKind.Null, q.GetProperty("answer").ValueKind);
        });

        using (var answer = await AnswerAsync(caller, test.Id, test.Questions[1].QuestionId, 0))
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }

        using var after = await ReadJsonAsync(caller, $"/api/tests/{test.Id}");
        var questions = after.RootElement.GetProperty("questions").EnumerateArray().ToList();
        Assert.All(questions, q => Assert.False(q.TryGetProperty("correctOptionIndex", out _)));
        Assert.Equal(JsonValueKind.Null, questions[0].GetProperty("answer").ValueKind);
        Assert.Equal(JsonValueKind.Null, questions[2].GetProperty("answer").ValueKind);
        var answered = questions[1].GetProperty("answer");
        Assert.Equal(2, answered.GetProperty("correctOptionIndex").GetInt32());
        Assert.Equal(0, answered.GetProperty("selectedOptionIndex").GetInt32());
        Assert.False(answered.GetProperty("isCorrect").GetBoolean());
        Assert.Equal(0, after.RootElement.GetProperty("correctCount").GetInt32());
        Assert.Equal(1, after.RootElement.GetProperty("incorrectCount").GetInt32());
    }

    [Fact]
    public async Task Answers_are_scored_on_the_server_and_a_repeated_answer_returns_409()
    {
        using var caller = await api.CreateCallerAsync();
        var article = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);
        using var start = await StartAsync(caller, article);
        var test = await ReadTestAsync(start);

        // Any order of the test's questions is accepted.
        using var correct = await AnswerAsync(caller, test.Id, test.Questions[2].QuestionId, 3);
        using var wrong = await AnswerAsync(caller, test.Id, test.Questions[0].QuestionId, 0);
        using var repeated = await AnswerAsync(caller, test.Id, test.Questions[0].QuestionId, 1);

        Assert.Equal(HttpStatusCode.OK, correct.StatusCode);
        var correctResult = await ReadResultAsync(correct);
        Assert.True(correctResult.IsCorrect);
        Assert.Equal(3, correctResult.CorrectOptionIndex);
        Assert.False(correctResult.Completed);

        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        var wrongResult = await ReadResultAsync(wrong);
        Assert.False(wrongResult.IsCorrect);
        Assert.Equal(1, wrongResult.CorrectOptionIndex);
        Assert.Equal(1, wrongResult.CorrectCount);
        Assert.Equal(1, wrongResult.IncorrectCount);

        Assert.Equal(HttpStatusCode.Conflict, repeated.StatusCode);
        await using var db = api.CreateContext(caller.AccountId);
        var saved = await db.Answers.SingleAsync(a => a.QuestionId == test.Questions[0].QuestionId);
        Assert.Equal(0, saved.SelectedOptionIndex);
        Assert.True(saved.IsPostAdd);
    }

    [Fact]
    public async Task Invalid_answers_return_400_and_save_nothing()
    {
        using var caller = await api.CreateCallerAsync();
        var article = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2]);
        var otherArticle = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1]);
        using var start = await StartAsync(caller, article);
        var test = await ReadTestAsync(start);
        await using (var lookup = api.CreateContext(caller.AccountId))
        {
            var outside = await lookup.Questions.Where(q => q.ArticleId == otherArticle).Select(q => q.Id).SingleAsync();

            using var indexTooHigh = await AnswerAsync(caller, test.Id, test.Questions[0].QuestionId, 4);
            using var negativeIndex = await AnswerAsync(caller, test.Id, test.Questions[0].QuestionId, -1);
            using var outsideTest = await AnswerAsync(caller, test.Id, outside, 0);
            using var missingFields = await caller.Client.PostAsJsonAsync($"/api/tests/{test.Id}/answers", new { });

            Assert.Equal(HttpStatusCode.BadRequest, indexTooHigh.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, negativeIndex.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, outsideTest.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, missingFields.StatusCode);
        }

        await using var db = api.CreateContext(caller.AccountId);
        Assert.False(await db.Answers.AnyAsync());
    }

    [Fact]
    public async Task The_last_answer_completes_the_test_and_a_completed_test_takes_no_more_answers()
    {
        using var caller = await api.CreateCallerAsync();
        var article = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);
        using var start = await StartAsync(caller, article);
        var test = await ReadTestAsync(start);

        using var first = await AnswerAsync(caller, test.Id, test.Questions[0].QuestionId, 1);   // correct
        using var second = await AnswerAsync(caller, test.Id, test.Questions[1].QuestionId, 2);  // correct
        using var last = await AnswerAsync(caller, test.Id, test.Questions[2].QuestionId, 0);    // wrong

        Assert.False((await ReadResultAsync(first)).Completed);
        Assert.False((await ReadResultAsync(second)).Completed);
        var result = await ReadResultAsync(last);
        Assert.True(result.Completed);
        Assert.Equal(2, result.CorrectCount);
        Assert.Equal(1, result.IncorrectCount);

        using var state = await ReadJsonAsync(caller, $"/api/tests/{test.Id}");
        Assert.NotEqual(JsonValueKind.Null, state.RootElement.GetProperty("completedAt").ValueKind);
        Assert.Equal(2, state.RootElement.GetProperty("correctCount").GetInt32());
        Assert.Equal(1, state.RootElement.GetProperty("incorrectCount").GetInt32());

        using var afterCompletion = await AnswerAsync(caller, test.Id, test.Questions[0].QuestionId, 1);
        Assert.Equal(HttpStatusCode.Conflict, afterCompletion.StatusCode);
    }

    [Fact]
    public async Task Two_concurrent_starts_share_one_post_add_test()
    {
        using var caller = await api.CreateCallerAsync();
        var article = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);

        var responses = await Task.WhenAll(StartAsync(caller, article), StartAsync(caller, article));
        try
        {
            Assert.All(responses, r => Assert.True(r.IsSuccessStatusCode, $"Start returned {r.StatusCode}."));
            var ids = new List<Guid>();
            foreach (var response in responses)
            {
                ids.Add((await ReadTestAsync(response)).Id);
            }
            Assert.Single(ids.Distinct());

            await using var db = api.CreateContext(caller.AccountId);
            var sessions = await db.TestSessions.Where(s => s.ArticleId == article).ToListAsync();
            var session = Assert.Single(sessions);
            Assert.True(session.IsPostAdd);
            Assert.Equal(ids[0], session.Id);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    private sealed record AnswerDto(int SelectedOptionIndex, bool IsCorrect, int CorrectOptionIndex);

    private sealed record QuestionDto(Guid QuestionId, int Position, string Text, List<string> Options, AnswerDto? Answer);

    private sealed record TestDto(
        Guid Id, Guid? ArticleId, string? ArticleTitle, bool IsPostAdd, DateTimeOffset? CompletedAt,
        int CorrectCount, int IncorrectCount, List<QuestionDto> Questions);

    private sealed record ResultDto(bool IsCorrect, int CorrectOptionIndex, bool Completed, int CorrectCount, int IncorrectCount);

    private static Task<HttpResponseMessage> StartAsync(Caller caller, Guid articleId) =>
        caller.Client.PostAsync($"/api/articles/{articleId}/tests", content: null);

    private static Task<HttpResponseMessage> AnswerAsync(Caller caller, Guid testId, Guid questionId, int selectedOptionIndex) =>
        caller.Client.PostAsJsonAsync($"/api/tests/{testId}/answers", new { questionId, selectedOptionIndex });

    // Answers every question with its correct option (position % 4).
    private static async Task AnswerAllAsync(Caller caller, TestDto test)
    {
        foreach (var question in test.Questions)
        {
            using var response = await AnswerAsync(caller, test.Id, question.QuestionId, question.Position % 4);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    private static async Task<TestDto> ReadTestAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<TestDto>()
        ?? throw new InvalidOperationException("The response carried no test.");

    private static async Task<ResultDto> ReadResultAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<ResultDto>()
            ?? throw new InvalidOperationException("The response carried no answer result.");
    }

    private static async Task<JsonDocument> ReadJsonAsync(Caller caller, string path) =>
        await caller.Client.GetFromJsonAsync<JsonDocument>(path)
        ?? throw new InvalidOperationException($"{path} returned no body.");
}
