using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using rewise.Articles;
using rewise.Data;
using Xunit;

namespace rewise.Tests;

// Pins the article endpoints over HTTP: add, list, details with progress, manual retry, the daily limit and FR-003.
// There is no generation worker yet, so an added article stays Queued; other states are seeded through the barrier.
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
        await SeedRequestsAsync(caller.AccountId, seeded, Limits.DailyGenerationLimit - 1, DateTimeOffset.UtcNow.AddHours(-1));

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
        await SeedRequestsAsync(caller.AccountId, seeded, Limits.DailyGenerationLimit, DateTimeOffset.UtcNow.AddHours(-25));

        using var response = await caller.Client.PostAsJsonAsync("/api/articles", new { content = Content(Limits.MinContentLength) });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Another_accounts_requests_do_not_count_towards_the_limit()
    {
        using var other = await CreateAccountAsync();
        var seeded = await SeedArticleAsync(other.AccountId, GenerationStatus.Ready);
        await SeedRequestsAsync(other.AccountId, seeded, Limits.DailyGenerationLimit, DateTimeOffset.UtcNow.AddHours(-1));
        using var caller = await CreateAccountAsync();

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
    public async Task Details_before_ready_have_no_questions()
    {
        using var caller = await CreateAccountAsync();
        // Questions of a Generating article (e.g. left from an earlier attempt) are never shown.
        var article = await SeedArticleAsync(caller.AccountId, GenerationStatus.Generating, questionPositions: [1, 2]);

        using var details = await caller.Client.GetFromJsonAsync<JsonDocument>($"/api/articles/{article}");

        Assert.NotNull(details);
        Assert.Equal("Generating", details.RootElement.GetProperty("status").GetString());
        Assert.Equal(0, details.RootElement.GetProperty("questions").GetArrayLength());
        Assert.NotEqual(JsonValueKind.Undefined, details.RootElement.GetProperty("generationStartedAt").ValueKind);
    }

    [Fact]
    public async Task Details_at_ready_return_questions_ordered_by_position()
    {
        using var caller = await CreateAccountAsync();
        var article = await SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [3, 1, 2]);

        using var details = await caller.Client.GetFromJsonAsync<JsonDocument>($"/api/articles/{article}");

        Assert.NotNull(details);
        var root = details.RootElement;
        Assert.Equal("Ready", root.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("error").ValueKind);
        var questions = root.GetProperty("questions").EnumerateArray().ToList();
        Assert.Equal([1, 2, 3], questions.Select(q => q.GetProperty("position").GetInt32()));
        Assert.All(questions, q => Assert.Equal(4, q.GetProperty("options").GetArrayLength()));
        Assert.Equal("Question 1", questions[0].GetProperty("text").GetString());
        Assert.Equal(1, questions[0].GetProperty("correctOptionIndex").GetInt32());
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
    public async Task Retry_over_the_daily_limit_returns_429_and_leaves_the_article_failed()
    {
        using var caller = await CreateAccountAsync();
        var article = await SeedArticleAsync(caller.AccountId, GenerationStatus.Failed);
        await SeedRequestsAsync(caller.AccountId, article, Limits.DailyGenerationLimit, DateTimeOffset.UtcNow.AddHours(-1));

        using var retry = await caller.Client.PostAsync($"/api/articles/{article}/retry", content: null);

        Assert.Equal(HttpStatusCode.TooManyRequests, retry.StatusCode);
        await using var db = api.CreateContext(caller.AccountId);
        Assert.Equal(GenerationStatus.Failed, (await db.Articles.SingleAsync(a => a.Id == article)).GenerationStatus);
        Assert.Equal(Limits.DailyGenerationLimit, await db.GenerationRequests.CountAsync());
    }

    [Theory]
    [InlineData("POST", "/api/articles")]
    [InlineData("GET", "/api/articles")]
    [InlineData("GET", "/api/articles/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/articles/00000000-0000-0000-0000-000000000001/retry")]
    public async Task Article_endpoints_without_a_token_return_401(string method, string path)
    {
        using var client = api.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
        {
            request.Content = JsonContent.Create(new { content = Content(Limits.MinContentLength) });
        }

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private const string SeededContent = "Seeded article content.";

    private sealed record CreatedDto(Guid Id);

    // A logged-in client plus its account id, for assertions through the barrier.
    private sealed record Caller(HttpClient Client, Guid AccountId) : IDisposable
    {
        public void Dispose() => Client.Dispose();
    }

    private async Task<Caller> CreateAccountAsync()
    {
        var email = ApiFactory.NewEmail();
        using (var register = await api.RegisterAsync(email, ApiFactory.Password))
        {
            register.EnsureSuccessStatusCode();
        }

        using var login = await api.LoginAsync(email, ApiFactory.Password);
        login.EnsureSuccessStatusCode();
        var tokens = await login.Content.ReadFromJsonAsync<AccessTokenResponse>()
            ?? throw new InvalidOperationException("Login returned no token response.");

        await using var db = api.CreateContext();
        var accountId = await db.Users.Where(a => a.Email == email).Select(a => a.Id).SingleAsync();
        return new Caller(api.CreateClient(tokens.AccessToken), accountId);
    }

    // Words separated by spaces, exactly `length` characters long, with no leading or trailing whitespace.
    private static string Content(int length)
    {
        const string words = "spaced repetition moves each review further out after a correct answer ";
        var text = string.Concat(Enumerable.Repeat(words, length / words.Length + 1))[..length];
        return text.TrimEnd().PadRight(length, 'x');
    }

    // An article in a given state, written as its owner, as the generation worker will later do.
    private async Task<Guid> SeedArticleAsync(
        Guid accountId, GenerationStatus status, DateTimeOffset? createdAt = null, int[]? questionPositions = null)
    {
        var at = createdAt ?? DateTimeOffset.UtcNow;
        await using var db = api.CreateContext(accountId);
        var article = new Article
        {
            Title = "Seeded",
            Content = SeededContent,
            GenerationStatus = status,
            GenerationAttempts = status == GenerationStatus.Failed ? 2 : 0,
            GenerationStartedAt = status == GenerationStatus.Queued ? null : at,
            GenerationError = status == GenerationStatus.Failed ? "Transient" : null,
            CreatedAt = at,
            UpdatedAt = at,
        };
        foreach (var position in questionPositions ?? [])
        {
            article.Questions.Add(new Question
            {
                Position = position,
                Text = $"Question {position}",
                Options = ["A", "B", "C", "D"],
                CorrectOptionIndex = position % 4,
                CreatedAt = at,
            });
        }
        db.Articles.Add(article);
        await db.SaveChangesAsync();
        return article.Id;
    }

    private async Task SeedRequestsAsync(Guid accountId, Guid articleId, int count, DateTimeOffset requestedAt)
    {
        await using var db = api.CreateContext(accountId);
        for (var i = 0; i < count; i++)
        {
            db.GenerationRequests.Add(new GenerationRequest
            {
                ArticleId = articleId,
                Kind = GenerationRequestKind.Add,
                RequestedAt = requestedAt,
            });
        }
        await db.SaveChangesAsync();
    }

    private async Task<string> ReadTitleAsync(Caller caller, HttpResponseMessage created)
    {
        var dto = await created.Content.ReadFromJsonAsync<CreatedDto>();
        Assert.NotNull(dto);
        await using var db = api.CreateContext(caller.AccountId);
        return (await db.Articles.SingleAsync(a => a.Id == dto.Id)).Title;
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
