using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using rewise.Api;
using rewise.Articles;
using rewise.Data;
using rewise.Generation;
using Xunit;

namespace rewise.Tests;

// Pins the article endpoints over HTTP: add, list, details with progress, manual retry, exclusion from the draw
// (FR-006), the daily limit and FR-003.
// The generation worker is off in ApiFactory, so an added article stays Queued; other states are seeded through the barrier.
public sealed class ArticleEndpointsTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private ArticleOptions Limits => api.Services.GetRequiredService<IOptions<ArticleOptions>>().Value;

    [Fact]
    public async Task Add_returns_201_with_location_and_saves_a_queued_article_with_an_add_request()
    {
        using var caller = await CreateAccountAsync();

        using var response = await caller.Client.PostAsJsonAsync("/api/articles", new { title = "My title", content = Content(Limits.MinContentLength) });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<CreatedDto>();
        Assert.NotNull(created);
        Assert.Equal($"/api/articles/{created.Id}", response.Headers.Location?.OriginalString);

        await using var db = api.CreateContext(caller.AccountId);
        var article = await db.Articles.SingleAsync(a => a.Id == created.Id);
        Assert.Equal("My title", article.Title);
        Assert.Equal(GenerationStatus.Queued, article.GenerationStatus);
        Assert.Equal(0, article.GenerationAttempts);
        Assert.Equal(caller.AccountId, article.AccountId);
        var request = await db.GenerationRequests.SingleAsync(r => r.ArticleId == created.Id);
        Assert.Equal(GenerationRequestKind.Add, request.Kind);

        using var details = await caller.Client.GetFromJsonAsync<JsonDocument>(response.Headers.Location);
        Assert.NotNull(details);
        Assert.Equal("Queued", details.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_201_means_the_sent_content_is_saved_trimmed()
    {
        using var caller = await CreateAccountAsync();
        var content = "  \n\t" + Content(Limits.MinContentLength + 20) + " \r\n  ";

        using var response = await caller.Client.PostAsJsonAsync("/api/articles", new { title = "Saved as sent", content });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<CreatedDto>();
        Assert.NotNull(created);
        // Read back through the owner's barrier: the stored text is exactly what was sent, minus outer whitespace.
        await using var db = api.CreateContext(caller.AccountId);
        var article = await db.Articles.AsNoTracking().SingleAsync(a => a.Id == created.Id);
        Assert.Equal(content.Trim(), article.Content);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("whitespace")]
    [InlineData("too-short")]
    [InlineData("too-short-after-trim")]
    [InlineData("too-long")]
    public async Task Content_outside_the_limits_returns_400_and_saves_nothing(string kind)
    {
        using var caller = await CreateAccountAsync();
        var content = kind switch
        {
            "empty" => "",
            "whitespace" => new string(' ', Limits.MinContentLength + 10),
            "too-short" => Content(Limits.MinContentLength - 1),
            "too-short-after-trim" => "   \n" + Content(Limits.MinContentLength - 1) + "\n   ",
            "too-long" => Content(Limits.MaxContentLength + 1),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        using var response = await caller.Client.PostAsJsonAsync("/api/articles", new { content });

        var errors = await ReadValidationErrorsAsync(response);
        Assert.Contains("content", errors.Keys);
        await AssertNothingSavedAsync(caller.AccountId);
    }

    [Fact]
    public async Task Missing_content_returns_400_and_saves_nothing()
    {
        using var caller = await CreateAccountAsync();

        using var response = await caller.Client.PostAsJsonAsync("/api/articles", new { title = "Only a title" });

        var errors = await ReadValidationErrorsAsync(response);
        Assert.Contains("content", errors.Keys);
        await AssertNothingSavedAsync(caller.AccountId);
    }

    [Fact]
    public async Task Content_at_the_limits_after_trim_is_accepted()
    {
        using var caller = await CreateAccountAsync();

        using var shortest = await caller.Client.PostAsJsonAsync("/api/articles", new { content = "  \n" + Content(Limits.MinContentLength) + "\n  " });
        using var longest = await caller.Client.PostAsJsonAsync("/api/articles", new { content = Content(Limits.MaxContentLength) });

        Assert.Equal(HttpStatusCode.Created, shortest.StatusCode);
        Assert.Equal(HttpStatusCode.Created, longest.StatusCode);
    }

    [Fact]
    public async Task Title_over_the_limit_returns_400_and_saves_nothing()
    {
        using var caller = await CreateAccountAsync();

        using var response = await caller.Client.PostAsJsonAsync("/api/articles",
            new { title = new string('t', Limits.MaxTitleLength + 1), content = Content(Limits.MinContentLength) });

        var errors = await ReadValidationErrorsAsync(response);
        Assert.Contains("title", errors.Keys);
        await AssertNothingSavedAsync(caller.AccountId);
    }

    [Fact]
    public async Task Missing_title_defaults_to_the_first_non_empty_line_of_the_content()
    {
        using var caller = await CreateAccountAsync();
        var content = "\n   \n  How spaced repetition works  \r\n" + Content(Limits.MinContentLength);

        using var response = await caller.Client.PostAsJsonAsync("/api/articles", new { title = "   ", content });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("How spaced repetition works", await ReadTitleAsync(caller, response));
    }

    [Fact]
    public async Task Default_title_is_cut_to_the_title_limit()
    {
        using var caller = await CreateAccountAsync();
        var firstLine = new string('x', Limits.MaxTitleLength + 50);

        using var response = await caller.Client.PostAsJsonAsync("/api/articles",
            new { content = firstLine + "\n" + Content(Limits.MinContentLength) });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(firstLine[..Limits.MaxTitleLength], await ReadTitleAsync(caller, response));
    }

    [Fact]
    public async Task Add_over_the_daily_limit_returns_429_and_saves_nothing()
    {
        using var caller = await CreateAccountAsync();
        var seeded = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready);
        await api.SeedRequestsAsync(caller.AccountId, seeded, Limits.DailyGenerationLimit - 1, DateTimeOffset.UtcNow.AddHours(-1));

        // The last request under the limit still goes through...
        using var last = await caller.Client.PostAsJsonAsync("/api/articles", new { content = Content(Limits.MinContentLength) });
        Assert.Equal(HttpStatusCode.Created, last.StatusCode);

        // ...the next one does not, and its text is not saved.
        using var over = await caller.Client.PostAsJsonAsync("/api/articles", new { content = Content(Limits.MinContentLength) });

        Assert.Equal(HttpStatusCode.TooManyRequests, over.StatusCode);
        var problem = await over.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Contains(Limits.DailyGenerationLimit.ToString(), problem.Detail);

        await using var db = api.CreateContext(caller.AccountId);
        Assert.Equal(2, await db.Articles.CountAsync());
        Assert.Equal(Limits.DailyGenerationLimit, await db.GenerationRequests.CountAsync());
    }

    [Fact]
    public async Task Requests_older_than_24_hours_do_not_count_towards_the_limit()
    {
        using var caller = await CreateAccountAsync();
        var seeded = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready);
        await api.SeedRequestsAsync(caller.AccountId, seeded, Limits.DailyGenerationLimit, DateTimeOffset.UtcNow.AddHours(-25));

        using var response = await caller.Client.PostAsJsonAsync("/api/articles", new { content = Content(Limits.MinContentLength) });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Another_accounts_requests_do_not_count_towards_the_limit()
    {
        using var other = await CreateAccountAsync();
        var seeded = await SeedArticleAsync(other.AccountId, GenerationStatus.Ready);
        await api.SeedRequestsAsync(other.AccountId, seeded, Limits.DailyGenerationLimit, DateTimeOffset.UtcNow.AddHours(-1));
        using var caller = await CreateAccountAsync();

        using var response = await caller.Client.PostAsJsonAsync("/api/articles", new { content = Content(Limits.MinContentLength) });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Add_without_an_api_key_returns_409_api_key_required_and_saves_nothing()
    {
        using var caller = await api.CreateCallerAsync();

        using var response = await caller.Client.PostAsJsonAsync("/api/articles", new { content = Content(Limits.MinContentLength) });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(ArticleEndpoints.ApiKeyRequiredCode, await ReadProblemCodeAsync(response));
        // No article and no generation request: the daily limit is not used either.
        await AssertNothingSavedAsync(caller.AccountId);
    }

    [Fact]
    public async Task Add_without_an_api_key_still_validates_the_body_first()
    {
        using var caller = await api.CreateCallerAsync();

        using var response = await caller.Client.PostAsJsonAsync("/api/articles", new { content = "too short" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertNothingSavedAsync(caller.AccountId);
    }

    [Fact]
    public async Task Add_after_the_key_is_removed_returns_409_api_key_required()
    {
        using var caller = await CreateAccountAsync();
        await api.RemoveApiKeyAsync(caller.AccountId);

        using var response = await caller.Client.PostAsJsonAsync("/api/articles", new { content = Content(Limits.MinContentLength) });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(ArticleEndpoints.ApiKeyRequiredCode, await ReadProblemCodeAsync(response));
        await AssertNothingSavedAsync(caller.AccountId);
    }

    [Fact]
    public async Task Add_with_a_generator_that_needs_no_key_does_not_require_one()
    {
        // The Sample generator (Development only) calls no model, so an account without a key can add articles.
        await using var app = api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IQuestionGenerator>();
            services.AddSingleton<IQuestionGenerator, SampleQuestionGenerator>();
        }));
        using var caller = await api.CreateCallerAsync(app);

        using var response = await caller.Client.PostAsJsonAsync("/api/articles", new { content = Content(Limits.MinContentLength) });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task List_returns_own_articles_newest_first_without_content()
    {
        using var caller = await CreateAccountAsync();
        using var other = await CreateAccountAsync();
        var older = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, createdAt: DateTimeOffset.UtcNow.AddMinutes(-10));
        var newer = await SeedArticleAsync(caller.AccountId, GenerationStatus.Queued, createdAt: DateTimeOffset.UtcNow.AddMinutes(-1));
        await SeedArticleAsync(other.AccountId, GenerationStatus.Queued);

        using var list = await caller.Client.GetFromJsonAsync<JsonDocument>("/api/articles");

        Assert.NotNull(list);
        var items = list.RootElement.EnumerateArray().ToList();
        Assert.Equal([newer, older], items.Select(i => i.GetProperty("id").GetGuid()));
        Assert.Equal(["Queued", "Ready"], items.Select(i => i.GetProperty("status").GetString()));
        Assert.All(items, i => Assert.False(i.TryGetProperty("content", out _)));
        Assert.All(items, i => Assert.True(i.TryGetProperty("title", out _) && i.TryGetProperty("createdAt", out _)));
    }

    [Fact]
    public async Task Details_of_another_accounts_or_a_missing_article_return_404()
    {
        using var owner = await CreateAccountAsync();
        using var other = await CreateAccountAsync();
        var article = await SeedArticleAsync(owner.AccountId, GenerationStatus.Ready, questionPositions: [1]);

        using var foreign = await other.Client.GetAsync($"/api/articles/{article}");
        using var missing = await other.Client.GetAsync($"/api/articles/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Details_before_ready_count_no_questions()
    {
        using var caller = await CreateAccountAsync();
        // Questions of a Generating article (e.g. left from an earlier attempt) are never counted.
        var article = await SeedArticleAsync(caller.AccountId, GenerationStatus.Generating, questionPositions: [1, 2]);

        using var details = await caller.Client.GetFromJsonAsync<JsonDocument>($"/api/articles/{article}");

        Assert.NotNull(details);
        Assert.Equal("Generating", details.RootElement.GetProperty("status").GetString());
        Assert.Equal(0, details.RootElement.GetProperty("questionCount").GetInt32());
        Assert.NotEqual(JsonValueKind.Undefined, details.RootElement.GetProperty("generationStartedAt").ValueKind);
    }

    [Fact]
    public async Task Details_at_ready_count_questions_without_revealing_them_or_the_answer_key()
    {
        using var caller = await CreateAccountAsync();
        var article = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [3, 1, 2]);

        using var response = await caller.Client.GetAsync($"/api/articles/{article}");
        var json = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var details = JsonDocument.Parse(json);
        var root = details.RootElement;
        Assert.Equal("Ready", root.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("error").ValueKind);
        Assert.Equal(3, root.GetProperty("questionCount").GetInt32());
        Assert.False(root.TryGetProperty("questions", out _));
        Assert.DoesNotContain("correctOptionIndex", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Details_carry_the_post_add_test_summary_from_start_to_completion()
    {
        using var caller = await CreateAccountAsync();
        var article = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2]);

        using (var before = await caller.Client.GetFromJsonAsync<JsonDocument>($"/api/articles/{article}"))
        {
            Assert.NotNull(before);
            Assert.Equal(JsonValueKind.Null, before.RootElement.GetProperty("postAddTest").ValueKind);
        }

        using var started = await caller.Client.PostAsync($"/api/articles/{article}/tests", content: null);
        Assert.Equal(HttpStatusCode.Created, started.StatusCode);
        using var test = await started.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.NotNull(test);
        var testId = test.RootElement.GetProperty("id").GetGuid();
        var questionIds = test.RootElement.GetProperty("questions").EnumerateArray()
            .Select(q => q.GetProperty("questionId").GetGuid())
            .ToList();

        using (var inProgress = await caller.Client.GetFromJsonAsync<JsonDocument>($"/api/articles/{article}"))
        {
            Assert.NotNull(inProgress);
            var summary = inProgress.RootElement.GetProperty("postAddTest");
            Assert.Equal(testId, summary.GetProperty("id").GetGuid());
            Assert.Equal(JsonValueKind.Null, summary.GetProperty("completedAt").ValueKind);
        }

        // Position 1 is correct at index 1; position 2 is answered wrongly (its correct index is 2).
        using (var first = await caller.Client.PostAsJsonAsync($"/api/tests/{testId}/answers",
                   new { questionId = questionIds[0], selectedOptionIndex = 1 }))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }
        using (var second = await caller.Client.PostAsJsonAsync($"/api/tests/{testId}/answers",
                   new { questionId = questionIds[1], selectedOptionIndex = 0 }))
        {
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        }

        using var after = await caller.Client.GetFromJsonAsync<JsonDocument>($"/api/articles/{article}");
        Assert.NotNull(after);
        var completed = after.RootElement.GetProperty("postAddTest");
        Assert.Equal(testId, completed.GetProperty("id").GetGuid());
        Assert.NotEqual(JsonValueKind.Null, completed.GetProperty("completedAt").ValueKind);
        Assert.Equal(1, completed.GetProperty("correctCount").GetInt32());
        Assert.Equal(1, completed.GetProperty("incorrectCount").GetInt32());
    }

    [Fact]
    public async Task List_counts_questions_only_at_ready_and_has_no_test_fields_before_the_first_test()
    {
        using var caller = await CreateAccountAsync();
        var ready = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);
        // Questions of a Generating article (e.g. left from an earlier attempt) are never counted.
        var generating = await SeedArticleAsync(caller.AccountId, GenerationStatus.Generating, questionPositions: [1, 2]);

        using var response = await caller.Client.GetAsync("/api/articles");
        var json = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var list = JsonDocument.Parse(json);
        var readyItem = Item(list, ready);
        Assert.Equal(3, readyItem.GetProperty("questionCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, readyItem.GetProperty("openTestId").ValueKind);
        Assert.Equal(JsonValueKind.Null, readyItem.GetProperty("lastCompletedTest").ValueKind);
        Assert.Equal(0, Item(list, generating).GetProperty("questionCount").GetInt32());
        AssertNoQuestionsOrAnswerKey(json);
    }

    [Fact]
    public async Task List_last_completed_test_is_the_latest_of_any_kind_with_ties_going_to_the_larger_id()
    {
        using var caller = await CreateAccountAsync();
        var start = DateTimeOffset.UtcNow.AddHours(-3);

        // Only a completed post-add test: it is the last one, flagged as post-add, with its score.
        var postAddOnly = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);
        var postAddOnlyTest = await SeedTestAsync(caller, postAddOnly, isPostAdd: true, start, start.AddMinutes(5), correct: 2, incorrect: 1);

        // Post-add, then a later practice test: the practice test wins.
        var practiced = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);
        await SeedTestAsync(caller, practiced, isPostAdd: true, start, start.AddMinutes(5), correct: 3, incorrect: 0);
        var practiceTest = await SeedTestAsync(caller, practiced, isPostAdd: false, start.AddHours(1), start.AddHours(1).AddMinutes(5), correct: 1, incorrect: 2);

        // Two tests completed at the same instant: the larger id wins (uuid order is the string order).
        var tied = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);
        var tieAt = start.AddHours(2);
        var tiedFirst = await SeedTestAsync(caller, tied, isPostAdd: true, start, tieAt, correct: 3, incorrect: 0);
        var tiedSecond = await SeedTestAsync(caller, tied, isPostAdd: false, start.AddHours(1), tieAt, correct: 0, incorrect: 3);
        var tieWinner = string.CompareOrdinal(tiedFirst.ToString(), tiedSecond.ToString()) > 0 ? tiedFirst : tiedSecond;

        using var list = await caller.Client.GetFromJsonAsync<JsonDocument>("/api/articles");

        Assert.NotNull(list);
        var onlyPostAdd = Item(list, postAddOnly).GetProperty("lastCompletedTest");
        Assert.Equal(postAddOnlyTest, onlyPostAdd.GetProperty("id").GetGuid());
        Assert.True(onlyPostAdd.GetProperty("isPostAdd").GetBoolean());
        Assert.Equal(2, onlyPostAdd.GetProperty("correctCount").GetInt32());
        Assert.Equal(1, onlyPostAdd.GetProperty("incorrectCount").GetInt32());
        Assert.Equal(start.AddMinutes(5), onlyPostAdd.GetProperty("completedAt").GetDateTimeOffset(), TimeSpan.FromMilliseconds(1));

        var latest = Item(list, practiced).GetProperty("lastCompletedTest");
        Assert.Equal(practiceTest, latest.GetProperty("id").GetGuid());
        Assert.False(latest.GetProperty("isPostAdd").GetBoolean());
        Assert.Equal(1, latest.GetProperty("correctCount").GetInt32());
        Assert.Equal(2, latest.GetProperty("incorrectCount").GetInt32());

        Assert.Equal(tieWinner, Item(list, tied).GetProperty("lastCompletedTest").GetProperty("id").GetGuid());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task List_and_details_carry_the_open_test(bool postAdd)
    {
        using var caller = await CreateAccountAsync();
        var article = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);
        var start = DateTimeOffset.UtcNow.AddHours(-1);
        if (!postAdd)
        {
            await SeedTestAsync(caller, article, isPostAdd: true, start, start.AddMinutes(5), correct: 3, incorrect: 0);
        }
        var open = await SeedTestAsync(caller, article, isPostAdd: postAdd, start.AddMinutes(10), completedAt: null, correct: 1, incorrect: 0);

        using var list = await caller.Client.GetFromJsonAsync<JsonDocument>("/api/articles");
        using var details = await caller.Client.GetFromJsonAsync<JsonDocument>($"/api/articles/{article}");

        Assert.NotNull(list);
        Assert.NotNull(details);
        Assert.Equal(open, Item(list, article).GetProperty("openTestId").GetGuid());
        Assert.Equal(open, details.RootElement.GetProperty("openTestId").GetGuid());
        // An open test is not completed, so it is never the last test or counted.
        Assert.Equal(postAdd ? 0 : 1, details.RootElement.GetProperty("completedTestCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, details.RootElement.GetProperty("lastTest").ValueKind);
    }

    [Fact]
    public async Task Details_last_test_excludes_the_post_add_test_and_the_completed_count_includes_it()
    {
        using var caller = await CreateAccountAsync();
        var start = DateTimeOffset.UtcNow.AddHours(-3);
        var postAddOnly = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);
        await SeedTestAsync(caller, postAddOnly, isPostAdd: true, start, start.AddMinutes(5), correct: 3, incorrect: 0);
        var practiced = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);
        await SeedTestAsync(caller, practiced, isPostAdd: true, start, start.AddMinutes(5), correct: 3, incorrect: 0);
        await SeedTestAsync(caller, practiced, isPostAdd: false, start.AddHours(1), start.AddHours(1).AddMinutes(5), correct: 2, incorrect: 1);
        var later = await SeedTestAsync(caller, practiced, isPostAdd: false, start.AddHours(2), start.AddHours(2).AddMinutes(5), correct: 1, incorrect: 2);

        using var onlyPostAdd = await caller.Client.GetFromJsonAsync<JsonDocument>($"/api/articles/{postAddOnly}");
        using var response = await caller.Client.GetAsync($"/api/articles/{practiced}");
        var json = await response.Content.ReadAsStringAsync();

        Assert.NotNull(onlyPostAdd);
        Assert.Equal(JsonValueKind.Null, onlyPostAdd.RootElement.GetProperty("lastTest").ValueKind);
        Assert.Equal(1, onlyPostAdd.RootElement.GetProperty("completedTestCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, onlyPostAdd.RootElement.GetProperty("openTestId").ValueKind);

        using var details = JsonDocument.Parse(json);
        var lastTest = details.RootElement.GetProperty("lastTest");
        Assert.Equal(later, lastTest.GetProperty("id").GetGuid());
        Assert.False(lastTest.GetProperty("isPostAdd").GetBoolean());
        Assert.Equal(1, lastTest.GetProperty("correctCount").GetInt32());
        Assert.Equal(2, lastTest.GetProperty("incorrectCount").GetInt32());
        Assert.Equal(3, details.RootElement.GetProperty("completedTestCount").GetInt32());
        AssertNoQuestionsOrAnswerKey(json);
    }

    [Fact]
    public async Task A_test_started_after_the_post_add_test_shows_as_open_and_then_as_the_last_test()
    {
        using var caller = await CreateAccountAsync();
        var article = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2]);
        await CompleteTestThroughApiAsync(caller, article, expectPostAdd: true, correctFirst: true);

        using var started = await caller.Client.PostAsync($"/api/articles/{article}/tests", content: null);
        Assert.Equal(HttpStatusCode.Created, started.StatusCode);
        using var test = await started.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.NotNull(test);
        Assert.False(test.RootElement.GetProperty("isPostAdd").GetBoolean());
        var testId = test.RootElement.GetProperty("id").GetGuid();

        using (var open = await caller.Client.GetFromJsonAsync<JsonDocument>($"/api/articles/{article}"))
        {
            Assert.NotNull(open);
            Assert.Equal(testId, open.RootElement.GetProperty("openTestId").GetGuid());
            Assert.Equal(JsonValueKind.Null, open.RootElement.GetProperty("lastTest").ValueKind);
        }

        await AnswerAllAsync(caller, test, correctFirst: false);

        using var after = await caller.Client.GetFromJsonAsync<JsonDocument>($"/api/articles/{article}");
        Assert.NotNull(after);
        var root = after.RootElement;
        Assert.Equal(JsonValueKind.Null, root.GetProperty("openTestId").ValueKind);
        var lastTest = root.GetProperty("lastTest");
        Assert.Equal(testId, lastTest.GetProperty("id").GetGuid());
        Assert.Equal(0, lastTest.GetProperty("correctCount").GetInt32());
        Assert.Equal(2, lastTest.GetProperty("incorrectCount").GetInt32());
        Assert.Equal(2, root.GetProperty("completedTestCount").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, root.GetProperty("postAddTest").GetProperty("completedAt").ValueKind);
    }

    [Fact]
    public async Task Retry_of_a_queued_article_returns_409()
    {
        using var caller = await CreateAccountAsync();
        using var added = await caller.Client.PostAsJsonAsync("/api/articles", new { content = Content(Limits.MinContentLength) });
        var created = await added.Content.ReadFromJsonAsync<CreatedDto>();
        Assert.NotNull(created);

        using var retry = await caller.Client.PostAsync($"/api/articles/{created.Id}/retry", content: null);

        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
        await using var db = api.CreateContext(caller.AccountId);
        Assert.Equal(1, await db.GenerationRequests.CountAsync(r => r.ArticleId == created.Id));
    }

    [Fact]
    public async Task Retry_of_a_failed_article_returns_202_requeues_it_and_logs_a_retry_request()
    {
        using var caller = await CreateAccountAsync();
        var article = await SeedArticleAsync(caller.AccountId, GenerationStatus.Failed);

        using var retry = await caller.Client.PostAsync($"/api/articles/{article}/retry", content: null);

        Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
        await using var db = api.CreateContext(caller.AccountId);
        var saved = await db.Articles.SingleAsync(a => a.Id == article);
        Assert.Equal(GenerationStatus.Queued, saved.GenerationStatus);
        Assert.Equal(0, saved.GenerationAttempts);
        Assert.Null(saved.GenerationError);
        Assert.Equal(SeededContent, saved.Content);
        Assert.Equal(GenerationRequestKind.Retry,
            (await db.GenerationRequests.SingleAsync(r => r.ArticleId == article)).Kind);
    }

    [Fact]
    public async Task Retry_of_another_accounts_article_returns_404_and_changes_nothing()
    {
        using var owner = await CreateAccountAsync();
        using var other = await CreateAccountAsync();
        var article = await SeedArticleAsync(owner.AccountId, GenerationStatus.Failed);

        using var retry = await other.Client.PostAsync($"/api/articles/{article}/retry", content: null);

        Assert.Equal(HttpStatusCode.NotFound, retry.StatusCode);
        await using var db = api.CreateContext(owner.AccountId);
        Assert.Equal(GenerationStatus.Failed, (await db.Articles.SingleAsync(a => a.Id == article)).GenerationStatus);
        Assert.False(await db.GenerationRequests.AnyAsync(r => r.ArticleId == article));
        await AssertNothingSavedAsync(other.AccountId);
    }

    [Fact]
    public async Task Retry_without_an_api_key_returns_409_api_key_required_and_leaves_the_article_failed()
    {
        using var caller = await api.CreateCallerAsync();
        var article = await SeedArticleAsync(caller.AccountId, GenerationStatus.Failed);

        using var retry = await caller.Client.PostAsync($"/api/articles/{article}/retry", content: null);

        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
        Assert.Equal(ArticleEndpoints.ApiKeyRequiredCode, await ReadProblemCodeAsync(retry));
        await using var db = api.CreateContext(caller.AccountId);
        var saved = await db.Articles.SingleAsync(a => a.Id == article);
        Assert.Equal(GenerationStatus.Failed, saved.GenerationStatus);
        Assert.Equal(SeededContent, saved.Content);
        Assert.False(await db.GenerationRequests.AnyAsync());
    }

    [Fact]
    public async Task Retry_of_a_queued_article_without_an_api_key_is_the_plain_409()
    {
        // The state check comes first; its 409 carries no api-key-required code.
        using var caller = await api.CreateCallerAsync();
        var article = await SeedArticleAsync(caller.AccountId, GenerationStatus.Queued);

        using var retry = await caller.Client.PostAsync($"/api/articles/{article}/retry", content: null);

        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
        Assert.Null(await ReadProblemCodeAsync(retry));
    }

    [Fact]
    public async Task Retry_over_the_daily_limit_returns_429_and_leaves_the_article_failed()
    {
        using var caller = await CreateAccountAsync();
        var article = await SeedArticleAsync(caller.AccountId, GenerationStatus.Failed);
        await api.SeedRequestsAsync(caller.AccountId, article, Limits.DailyGenerationLimit, DateTimeOffset.UtcNow.AddHours(-1));

        using var retry = await caller.Client.PostAsync($"/api/articles/{article}/retry", content: null);

        Assert.Equal(HttpStatusCode.TooManyRequests, retry.StatusCode);
        await using var db = api.CreateContext(caller.AccountId);
        Assert.Equal(GenerationStatus.Failed, (await db.Articles.SingleAsync(a => a.Id == article)).GenerationStatus);
        Assert.Equal(Limits.DailyGenerationLimit, await db.GenerationRequests.CountAsync());
    }

    [Fact]
    public async Task Excluding_a_ready_article_returns_204_and_list_and_details_show_it_excluded()
    {
        using var caller = await CreateAccountAsync();
        var article = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);
        var untouched = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);

        using (var before = await caller.Client.GetFromJsonAsync<JsonDocument>($"/api/articles/{article}"))
        {
            Assert.NotNull(before);
            Assert.False(before.RootElement.GetProperty("excluded").GetBoolean());
        }

        using var response = await SetExclusionAsync(caller, article, excluded: true);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        using var list = await caller.Client.GetFromJsonAsync<JsonDocument>("/api/articles");
        using var details = await caller.Client.GetFromJsonAsync<JsonDocument>($"/api/articles/{article}");
        Assert.NotNull(list);
        Assert.NotNull(details);
        Assert.True(Item(list, article).GetProperty("excluded").GetBoolean());
        Assert.False(Item(list, untouched).GetProperty("excluded").GetBoolean());
        Assert.True(details.RootElement.GetProperty("excluded").GetBoolean());
        // Still Ready and still counted: exclusion only takes it out of the draw.
        Assert.Equal("Ready", details.RootElement.GetProperty("status").GetString());
        Assert.Equal(3, details.RootElement.GetProperty("questionCount").GetInt32());
    }

    [Fact]
    public async Task Including_an_excluded_article_returns_204_and_clears_the_exclusion()
    {
        using var caller = await CreateAccountAsync();
        var article = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2],
            excludedFromDrawAt: DateTimeOffset.UtcNow.AddDays(-1));

        using var response = await SetExclusionAsync(caller, article, excluded: false);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var list = await caller.Client.GetFromJsonAsync<JsonDocument>("/api/articles");
        using var details = await caller.Client.GetFromJsonAsync<JsonDocument>($"/api/articles/{article}");
        Assert.NotNull(list);
        Assert.NotNull(details);
        Assert.False(Item(list, article).GetProperty("excluded").GetBoolean());
        Assert.False(details.RootElement.GetProperty("excluded").GetBoolean());
        await using var db = api.CreateContext(caller.AccountId);
        Assert.Null((await db.Articles.SingleAsync(a => a.Id == article)).ExcludedFromDrawAt);
    }

    [Fact]
    public async Task Excluding_an_excluded_article_again_returns_204_and_keeps_the_first_exclusion_date()
    {
        using var caller = await CreateAccountAsync();
        var article = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2]);

        using (var first = await SetExclusionAsync(caller, article, excluded: true))
        {
            Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        }
        var (firstAt, firstUpdatedAt) = await ReadExclusionAsync(caller, article);
        Assert.NotNull(firstAt);

        using var again = await SetExclusionAsync(caller, article, excluded: true);

        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        var (againAt, againUpdatedAt) = await ReadExclusionAsync(caller, article);
        Assert.Equal(firstAt, againAt);
        Assert.Equal(firstUpdatedAt, againUpdatedAt);
    }

    [Fact]
    public async Task Exclusion_without_the_excluded_field_returns_400_and_changes_nothing()
    {
        using var caller = await CreateAccountAsync();
        var article = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2]);

        using var response = await caller.Client.PutAsJsonAsync($"/api/articles/{article}/exclusion", new { });

        var errors = await ReadValidationErrorsAsync(response);
        Assert.Contains("excluded", errors.Keys);
        Assert.Null((await ReadExclusionAsync(caller, article)).ExcludedFromDrawAt);
    }

    [Theory]
    [InlineData(GenerationStatus.Queued)]
    [InlineData(GenerationStatus.Generating)]
    [InlineData(GenerationStatus.Failed)]
    public async Task Exclusion_of_an_article_that_is_not_ready_returns_409_and_changes_nothing(GenerationStatus status)
    {
        using var caller = await CreateAccountAsync();
        var article = await SeedArticleAsync(caller.AccountId, status);
        var before = await ReadExclusionAsync(caller, article);

        using var response = await SetExclusionAsync(caller, article, excluded: true);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Contains(status.ToString(), problem.Detail);
        Assert.Equal(before, await ReadExclusionAsync(caller, article));
        Assert.Null(before.ExcludedFromDrawAt);
        await using var db = api.CreateContext(caller.AccountId);
        Assert.Equal(status, (await db.Articles.SingleAsync(a => a.Id == article)).GenerationStatus);
    }

    [Fact]
    public async Task Exclusion_of_a_missing_article_returns_404()
    {
        using var caller = await CreateAccountAsync();

        using var response = await SetExclusionAsync(caller, Guid.NewGuid(), excluded: true);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Exclusion_deletes_no_question_test_or_answer_of_the_article()
    {
        using var caller = await CreateAccountAsync();
        var article = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);
        var start = DateTimeOffset.UtcNow.AddHours(-2);
        await SeedTestAsync(caller, article, isPostAdd: true, start, start.AddMinutes(5), correct: 2, incorrect: 1);
        await SeedTestAsync(caller, article, isPostAdd: false, start.AddHours(1), start.AddHours(1).AddMinutes(5), correct: 1, incorrect: 2);
        var before = await CountHistoryAsync(caller, article);

        using (var excluded = await SetExclusionAsync(caller, article, excluded: true))
        {
            Assert.Equal(HttpStatusCode.NoContent, excluded.StatusCode);
        }
        Assert.Equal(before, await CountHistoryAsync(caller, article));

        using (var included = await SetExclusionAsync(caller, article, excluded: false))
        {
            Assert.Equal(HttpStatusCode.NoContent, included.StatusCode);
        }
        Assert.Equal(before, await CountHistoryAsync(caller, article));
        Assert.Equal((3, 2, 6), before);
    }

    [Fact]
    public async Task Excluding_through_the_api_takes_the_article_out_of_the_session_pool_and_including_brings_it_back()
    {
        using var caller = await CreateAccountAsync();
        // Two articles of 5 questions with a completed post-add test: the pool is exactly Sessions:QuestionCount (10).
        var excludedLater = await SeedQualifyingArticleAsync(caller);
        await SeedQualifyingArticleAsync(caller);

        using (var excluded = await SetExclusionAsync(caller, excludedLater, excluded: true))
        {
            Assert.Equal(HttpStatusCode.NoContent, excluded.StatusCode);
        }
        using (var below = await caller.Client.PostAsync("/api/sessions", content: null))
        {
            Assert.Equal(HttpStatusCode.Conflict, below.StatusCode);
            using var problem = await below.Content.ReadFromJsonAsync<JsonDocument>();
            Assert.NotNull(problem);
            Assert.Equal(5, problem.RootElement.GetProperty("availableQuestions").GetInt32());
            Assert.Equal(1, problem.RootElement.GetProperty("excludedArticles").GetInt32());
        }

        using (var included = await SetExclusionAsync(caller, excludedLater, excluded: false))
        {
            Assert.Equal(HttpStatusCode.NoContent, included.StatusCode);
        }
        using var started = await caller.Client.PostAsync("/api/sessions", content: null);

        Assert.Equal(HttpStatusCode.Created, started.StatusCode);
    }

    [Theory]
    [InlineData("POST", "/api/articles")]
    [InlineData("GET", "/api/articles")]
    [InlineData("GET", "/api/articles/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/articles/00000000-0000-0000-0000-000000000001/retry")]
    [InlineData("PUT", "/api/articles/00000000-0000-0000-0000-000000000001/exclusion")]
    public async Task Article_endpoints_without_a_token_return_401(string method, string path)
    {
        using var client = api.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
        {
            request.Content = JsonContent.Create(new { content = Content(Limits.MinContentLength) });
        }
        else if (method == "PUT")
        {
            request.Content = JsonContent.Create(new { excluded = true });
        }

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private const string SeededContent = ApiFactory.SeededContent;

    private sealed record CreatedDto(Guid Id);

    // With a model key: without one, add and retry stop at 409 api-key-required (tested on their own).
    private Task<Caller> CreateAccountAsync() => api.CreateCallerWithApiKeyAsync();

    // Words separated by spaces, exactly `length` characters long, with no leading or trailing whitespace.
    private static string Content(int length)
    {
        const string words = "spaced repetition moves each review further out after a correct answer ";
        var text = string.Concat(Enumerable.Repeat(words, length / words.Length + 1))[..length];
        return text.TrimEnd().PadRight(length, 'x');
    }

    private Task<Guid> SeedArticleAsync(
        Guid accountId, GenerationStatus status, DateTimeOffset? createdAt = null, int[]? questionPositions = null) =>
        api.SeedArticleAsync(accountId, status, createdAt, questionPositions);

    private Task<Guid> SeedTestAsync(
        Caller caller, Guid articleId, bool isPostAdd, DateTimeOffset startedAt, DateTimeOffset? completedAt, int correct, int incorrect) =>
        api.SeedTestSessionAsync(caller.AccountId, articleId, isPostAdd, startedAt, completedAt, correct, incorrect);

    private static Task<HttpResponseMessage> SetExclusionAsync(Caller caller, Guid articleId, bool excluded) =>
        caller.Client.PutAsJsonAsync($"/api/articles/{articleId}/exclusion", new { excluded });

    // The stored exclusion date and last update, read through the barrier as the owner.
    private async Task<(DateTimeOffset? ExcludedFromDrawAt, DateTimeOffset UpdatedAt)> ReadExclusionAsync(Caller caller, Guid articleId)
    {
        await using var db = api.CreateContext(caller.AccountId);
        var article = await db.Articles.AsNoTracking().SingleAsync(a => a.Id == articleId);
        return (article.ExcludedFromDrawAt, article.UpdatedAt);
    }

    private async Task<(int Questions, int Tests, int Answers)> CountHistoryAsync(Caller caller, Guid articleId)
    {
        await using var db = api.CreateContext(caller.AccountId);
        return (
            await db.Questions.CountAsync(q => q.ArticleId == articleId),
            await db.TestSessions.CountAsync(s => s.ArticleId == articleId),
            await db.Answers.CountAsync(a => db.TestSessions.Any(s => s.Id == a.TestSessionId && s.ArticleId == articleId)));
    }

    // A Ready article with 5 questions and a completed post-add test: the article is in the session pool.
    private async Task<Guid> SeedQualifyingArticleAsync(Caller caller)
    {
        var article = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        var at = DateTimeOffset.UtcNow;
        await SeedTestAsync(caller, article, isPostAdd: true, at, at, correct: 5, incorrect: 0);
        return article;
    }

    private static JsonElement Item(JsonDocument list, Guid articleId) =>
        list.RootElement.EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == articleId);

    // Seeded question texts are "Question {position}"; neither they nor the answer key may leave with an article.
    private static void AssertNoQuestionsOrAnswerKey(string json)
    {
        Assert.DoesNotContain("correctOptionIndex", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Question ", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"questions\"", json, StringComparison.OrdinalIgnoreCase);
    }

    // Starts the article's test through the API and answers all of it; returns the test id.
    private static async Task<Guid> CompleteTestThroughApiAsync(Caller caller, Guid articleId, bool expectPostAdd, bool correctFirst)
    {
        using var started = await caller.Client.PostAsync($"/api/articles/{articleId}/tests", content: null);
        Assert.Equal(HttpStatusCode.Created, started.StatusCode);
        using var test = await started.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.NotNull(test);
        Assert.Equal(expectPostAdd, test.RootElement.GetProperty("isPostAdd").GetBoolean());
        await AnswerAllAsync(caller, test, correctFirst);
        return test.RootElement.GetProperty("id").GetGuid();
    }

    // Seeded question at position p is correct at p % 4: answers the first question correctly when asked,
    // every other one wrongly.
    private static async Task AnswerAllAsync(Caller caller, JsonDocument test, bool correctFirst)
    {
        var testId = test.RootElement.GetProperty("id").GetGuid();
        var index = 0;
        foreach (var question in test.RootElement.GetProperty("questions").EnumerateArray())
        {
            var correctIndex = question.GetProperty("position").GetInt32() % 4;
            var selected = correctFirst && index == 0 ? correctIndex : (correctIndex + 1) % 4;
            using var answer = await caller.Client.PostAsJsonAsync($"/api/tests/{testId}/answers",
                new { questionId = question.GetProperty("questionId").GetGuid(), selectedOptionIndex = selected });
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            index++;
        }
    }

    private async Task<string> ReadTitleAsync(Caller caller, HttpResponseMessage created)
    {
        var dto = await created.Content.ReadFromJsonAsync<CreatedDto>();
        Assert.NotNull(dto);
        await using var db = api.CreateContext(caller.AccountId);
        return (await db.Articles.SingleAsync(a => a.Id == dto.Id)).Title;
    }

    // The ProblemDetails `code` extension, or null when the body has none.
    private static async Task<string?> ReadProblemCodeAsync(HttpResponseMessage response)
    {
        using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.NotNull(body);
        return body.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private async Task AssertNothingSavedAsync(Guid accountId)
    {
        await using var db = api.CreateContext(accountId);
        Assert.False(await db.Articles.AnyAsync());
        Assert.False(await db.GenerationRequests.AnyAsync());
    }

    private static async Task<IDictionary<string, string[]>> ReadValidationErrorsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        return problem.Errors;
    }
}
