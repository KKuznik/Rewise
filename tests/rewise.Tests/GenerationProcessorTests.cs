using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using rewise.Data;
using rewise.Generation;
using Xunit;

namespace rewise.Tests;

// The generation job (FR-007) against the real migrated schema, with the scriptable fake in place of OpenAI.
// Tests call ProcessNextAsync directly (the worker is off in ApiFactory); one test runs the real worker.
// Tests in a class run one at a time and each starts from an empty queue, so "the next job" is the test's own.
public sealed class GenerationProcessorTests(ApiFactory api) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private const string ArticleContent = "The pasted article text; generation must never change it.";

    private FakeQuestionGenerator Fake => api.Services.GetRequiredService<FakeQuestionGenerator>();

    private GenerationProcessor Processor => api.Services.GetRequiredService<GenerationProcessor>();

    private GenerationOptions Settings => api.Services.GetRequiredService<IOptions<GenerationOptions>>().Value;

    // Anything an earlier test left queued is processed (unscripted, so it succeeds) before this test seeds its own.
    public Task InitializeAsync() => DrainAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Success_turns_a_queued_article_ready_with_questions_owned_by_its_account()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        var id = await SeedArticleAsync(owner, title);

        Assert.True(await Processor.ProcessNextAsync(CancellationToken.None));

        var article = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Ready, article.GenerationStatus);
        Assert.Equal(1, article.GenerationAttempts);
        Assert.Null(article.GenerationError);
        Assert.Equal(ArticleContent, article.Content);
        Assert.Equal(1, Fake.CallsFor(title));

        var questions = await QuestionsAsync(owner, id);
        Assert.Equal([1, 2, 3, 4, 5], questions.Select(q => q.Position));
        Assert.All(questions, q => Assert.Equal(owner, q.AccountId));
        Assert.All(questions, q => Assert.Equal(4, q.Options.Count));
        // The fake's correct option is "Right n"; the shuffle moves it, the index follows.
        Assert.All(questions, q => Assert.Equal($"Right {q.Position}", q.Options[q.CorrectOptionIndex]));
        Assert.All(questions, q => Assert.Equal($"Question {q.Position}?", q.Text));
    }

    [Fact]
    public async Task One_transient_failure_requeues_and_the_retry_succeeds()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        Fake.Script(title, FakeQuestionGenerator.Fail(QuestionGenerationErrorCategory.Transient));
        var id = await SeedArticleAsync(owner, title);

        Assert.True(await Processor.ProcessNextAsync(CancellationToken.None));

        var requeued = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Queued, requeued.GenerationStatus);
        Assert.Equal(1, requeued.GenerationAttempts);
        Assert.Null(requeued.GenerationError);
        Assert.Empty(await QuestionsAsync(owner, id));

        Assert.True(await Processor.ProcessNextAsync(CancellationToken.None));

        var ready = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Ready, ready.GenerationStatus);
        Assert.Equal(2, ready.GenerationAttempts);
        Assert.Null(ready.GenerationError);
        Assert.Equal(2, Fake.CallsFor(title));
        Assert.Equal(5, (await QuestionsAsync(owner, id)).Count);
    }

    [Fact]
    public async Task Two_transient_failures_fail_the_article_without_questions_and_keep_its_content()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        Fake.Script(title,
            FakeQuestionGenerator.Fail(QuestionGenerationErrorCategory.Transient),
            FakeQuestionGenerator.Fail(QuestionGenerationErrorCategory.Transient));
        var id = await SeedArticleAsync(owner, title);

        await DrainAsync();

        var article = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Failed, article.GenerationStatus);
        Assert.Equal(Settings.MaxAttempts, article.GenerationAttempts);
        Assert.Equal("Transient", article.GenerationError);
        Assert.Equal(ArticleContent, article.Content);
        Assert.Equal(2, Fake.CallsFor(title));
        Assert.Empty(await QuestionsAsync(owner, id));
    }

    [Fact]
    public async Task Permanent_failure_fails_the_article_after_one_call()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        Fake.Script(title, FakeQuestionGenerator.Fail(QuestionGenerationErrorCategory.Permanent));
        var id = await SeedArticleAsync(owner, title);

        Assert.True(await Processor.ProcessNextAsync(CancellationToken.None));
        Assert.False(await Processor.ProcessNextAsync(CancellationToken.None));

        var article = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Failed, article.GenerationStatus);
        Assert.Equal(1, article.GenerationAttempts);
        Assert.Equal("Permanent", article.GenerationError);
        Assert.Equal(ArticleContent, article.Content);
        Assert.Equal(1, Fake.CallsFor(title));
        Assert.Empty(await QuestionsAsync(owner, id));
    }

    [Theory]
    [InlineData("four-questions")]
    [InlineData("three-options")]
    [InlineData("duplicate-option")]
    public async Task Bad_model_output_is_treated_as_invalid_output(string kind)
    {
        var bad = kind switch
        {
            "four-questions" => FakeQuestionGenerator.ValidSet(4),
            "three-options" => ReplaceFirst(new GeneratedQuestion("Which?", ["A", "B", "C"], 0)),
            "duplicate-option" => ReplaceFirst(new GeneratedQuestion("Which?", ["A", "B", "A", "D"], 0)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        Fake.Script(title, FakeQuestionGenerator.Return(bad), FakeQuestionGenerator.Return(bad));
        var id = await SeedArticleAsync(owner, title);

        Assert.True(await Processor.ProcessNextAsync(CancellationToken.None));

        var requeued = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Queued, requeued.GenerationStatus);
        Assert.Null(requeued.GenerationError);

        await DrainAsync();

        var failed = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Failed, failed.GenerationStatus);
        Assert.Equal("InvalidOutput", failed.GenerationError);
        Assert.Equal(ArticleContent, failed.Content);
        Assert.Equal(2, Fake.CallsFor(title));
        Assert.Empty(await QuestionsAsync(owner, id));
    }

    [Fact]
    public async Task Questions_of_two_accounts_land_in_the_right_account()
    {
        var a = await CreateAccountAsync();
        var b = await CreateAccountAsync();
        var articleOfA = await SeedArticleAsync(a, NewTitle());
        var articleOfB = await SeedArticleAsync(b, NewTitle());

        await DrainAsync();

        await using var asA = api.CreateContext(a);
        var questionsOfA = await asA.Questions.ToListAsync();
        Assert.Equal(5, questionsOfA.Count);
        Assert.All(questionsOfA, q => Assert.Equal(articleOfA, q.ArticleId));
        Assert.All(questionsOfA, q => Assert.Equal(a, q.AccountId));
        Assert.False(await asA.Questions.AnyAsync(q => q.ArticleId == articleOfB));

        await using var asB = api.CreateContext(b);
        var questionsOfB = await asB.Questions.ToListAsync();
        Assert.Equal(5, questionsOfB.Count);
        Assert.All(questionsOfB, q => Assert.Equal(articleOfB, q.ArticleId));
        Assert.All(questionsOfB, q => Assert.Equal(b, q.AccountId));
    }

    [Fact]
    public async Task Each_article_is_generated_with_its_owners_key()
    {
        var keyOfA = $"sk-key-of-a-{Guid.NewGuid():N}";
        var keyOfB = $"sk-key-of-b-{Guid.NewGuid():N}";
        var a = await api.CreateAccountRowWithApiKeyAsync(keyOfA);
        var b = await api.CreateAccountRowWithApiKeyAsync(keyOfB);
        var titleOfA = NewTitle();
        var titleOfB = NewTitle();
        await SeedArticleAsync(a, titleOfA);
        await SeedArticleAsync(b, titleOfB);

        await DrainAsync();

        Assert.Equal([keyOfA], Fake.KeysFor(titleOfA));
        Assert.Equal([keyOfB], Fake.KeysFor(titleOfB));
    }

    [Fact]
    public async Task A_key_removed_after_queueing_fails_the_article_as_api_key_missing_without_a_model_call()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        var id = await SeedArticleAsync(owner, title);
        await api.RemoveApiKeyAsync(owner);

        Assert.True(await Processor.ProcessNextAsync(CancellationToken.None));
        // Final at once: not re-queued for a retry.
        Assert.False(await Processor.ProcessNextAsync(CancellationToken.None));

        var article = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Failed, article.GenerationStatus);
        Assert.Equal(nameof(QuestionGenerationErrorCategory.ApiKeyMissing), article.GenerationError);
        // Never claimed: no attempt used.
        Assert.Equal(0, article.GenerationAttempts);
        Assert.Equal(ArticleContent, article.Content);
        Assert.Equal(0, Fake.CallsFor(title));
        Assert.Empty(await QuestionsAsync(owner, id));
    }

    [Fact]
    public async Task A_rejected_key_fails_the_article_after_one_call()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        Fake.Script(title, FakeQuestionGenerator.Fail(QuestionGenerationErrorCategory.ApiKeyRejected));
        var id = await SeedArticleAsync(owner, title);

        Assert.True(await Processor.ProcessNextAsync(CancellationToken.None));
        Assert.False(await Processor.ProcessNextAsync(CancellationToken.None));

        var article = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Failed, article.GenerationStatus);
        Assert.Equal(1, article.GenerationAttempts);
        Assert.Equal(nameof(QuestionGenerationErrorCategory.ApiKeyRejected), article.GenerationError);
        Assert.Equal(ArticleContent, article.Content);
        Assert.Equal(1, Fake.CallsFor(title));
        Assert.Empty(await QuestionsAsync(owner, id));
    }

    [Fact]
    public async Task Generating_older_than_the_lease_is_picked_up_again()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        var abandonedAt = DateTimeOffset.UtcNow.AddMinutes(-Settings.LeaseMinutes - 1);
        var id = await SeedArticleAsync(owner, title, GenerationStatus.Generating, startedAt: abandonedAt, attempts: 1);

        Assert.True(await Processor.ProcessNextAsync(CancellationToken.None));

        var article = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Ready, article.GenerationStatus);
        Assert.Equal(2, article.GenerationAttempts);
        Assert.Equal(1, Fake.CallsFor(title));
    }

    [Fact]
    public async Task Abandoned_generating_with_no_attempts_left_fails_without_calling_the_model()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        var abandonedAt = DateTimeOffset.UtcNow.AddMinutes(-Settings.LeaseMinutes - 1);
        var id = await SeedArticleAsync(owner, title, GenerationStatus.Generating, startedAt: abandonedAt, attempts: Settings.MaxAttempts);

        Assert.True(await Processor.ProcessNextAsync(CancellationToken.None));

        var article = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Failed, article.GenerationStatus);
        Assert.Equal(Settings.MaxAttempts, article.GenerationAttempts);
        Assert.Equal("Transient", article.GenerationError);
        Assert.Equal(ArticleContent, article.Content);
        Assert.Empty(await QuestionsAsync(owner, id));
        Assert.Equal(0, Fake.CallsFor(title));
    }

    [Fact]
    public async Task A_failure_after_another_worker_finished_does_not_overwrite_ready()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        var id = await SeedArticleAsync(owner, title);
        // While this worker waits for the model, another one finishes the same article.
        Fake.Script(title, () =>
        {
            FinishAsAnotherWorker(owner, id);
            return FakeQuestionGenerator.Fail(QuestionGenerationErrorCategory.Transient)();
        });

        Assert.True(await Processor.ProcessNextAsync(CancellationToken.None));

        var article = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Ready, article.GenerationStatus);
        Assert.Null(article.GenerationError);
        Assert.Equal(3, (await QuestionsAsync(owner, id)).Count);
    }

    [Fact]
    public async Task A_success_after_another_worker_finished_keeps_the_first_set()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        var id = await SeedArticleAsync(owner, title);
        Fake.Script(title, () =>
        {
            FinishAsAnotherWorker(owner, id);
            return FakeQuestionGenerator.ValidSet(5);
        });

        Assert.True(await Processor.ProcessNextAsync(CancellationToken.None));

        var article = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Ready, article.GenerationStatus);
        Assert.Equal(3, (await QuestionsAsync(owner, id)).Count);
    }

    [Fact]
    public void A_model_timeout_not_shorter_than_the_lease_stops_startup()
    {
        using var app = api.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Generation:Generator", GenerationOptions.OpenAiGenerator);
            builder.UseSetting("Generation:LeaseMinutes", "2");
            builder.UseSetting("OpenAI:TimeoutSeconds", "120");
        });

        var error = Assert.Throws<OptionsValidationException>(() => app.CreateClient());
        Assert.Contains("LeaseMinutes", error.Message);
    }

    [Fact]
    public async Task A_requeued_article_waits_for_the_retry_delay()
    {
        using var delayed = api.WithWebHostBuilder(builder => builder.UseSetting("Generation:RetryDelaySeconds", "30"));
        var processor = delayed.Services.GetRequiredService<GenerationProcessor>();
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        var id = await SeedArticleAsync(owner, title, attempts: 1);

        // Re-queued a moment ago: not picked up yet.
        Assert.False(await processor.ProcessNextAsync(CancellationToken.None));
        Assert.Equal(GenerationStatus.Queued, (await LoadAsync(owner, id)).GenerationStatus);

        await using (var db = api.CreateContext(owner))
        {
            var article = await db.Articles.SingleAsync(a => a.Id == id);
            article.UpdatedAt = DateTimeOffset.UtcNow.AddSeconds(-31);
            await db.SaveChangesAsync();
        }

        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));
        Assert.Equal(GenerationStatus.Ready, (await LoadAsync(owner, id)).GenerationStatus);
    }

    [Fact]
    public async Task Fresh_generating_is_left_alone()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        var startedAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        var id = await SeedArticleAsync(owner, title, GenerationStatus.Generating, startedAt: startedAt, attempts: 1);

        Assert.False(await Processor.ProcessNextAsync(CancellationToken.None));

        var article = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Generating, article.GenerationStatus);
        Assert.Equal(1, article.GenerationAttempts);
        Assert.Equal(0, Fake.CallsFor(title));
    }

    [Fact]
    public async Task Retry_through_the_api_after_a_failure_generates_again()
    {
        using var caller = await CreateCallerAsync(api);
        var owner = caller.AccountId;
        var title = NewTitle();
        Fake.Script(title, FakeQuestionGenerator.Fail(QuestionGenerationErrorCategory.Permanent));
        var id = await SeedArticleAsync(owner, title);
        await DrainAsync();
        Assert.Equal(GenerationStatus.Failed, (await LoadAsync(owner, id)).GenerationStatus);

        using var retry = await caller.Client.PostAsync($"/api/articles/{id}/retry", content: null);
        Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);

        Assert.True(await Processor.ProcessNextAsync(CancellationToken.None));

        var article = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Ready, article.GenerationStatus);
        Assert.Equal(1, article.GenerationAttempts);
        Assert.Null(article.GenerationError);
        Assert.Equal(2, Fake.CallsFor(title));
        Assert.Equal(5, (await QuestionsAsync(owner, id)).Count);
    }

    [Fact]
    public async Task With_the_worker_on_an_added_article_becomes_ready()
    {
        // The same app and database, with the hosted worker on and a short poll interval.
        await using var withWorker = api.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Generation:WorkerEnabled", "true");
            builder.UseSetting("Generation:PollIntervalSeconds", "1");
        });
        using var caller = await CreateCallerAsync(withWorker);
        var client = caller.Client;
        var content = string.Concat(Enumerable.Repeat("Spaced repetition moves each review further out. ", 20));

        using var added = await client.PostAsJsonAsync("/api/articles", new { title = NewTitle(), content });
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        var location = added.Headers.Location ?? throw new InvalidOperationException("No Location header.");

        var deadline = DateTime.UtcNow.AddSeconds(30);
        JsonElement details;
        do
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250));
            details = await client.GetFromJsonAsync<JsonElement>(location);
        }
        while (details.GetProperty("status").GetString() != "Ready" && DateTime.UtcNow < deadline);

        Assert.Equal("Ready", details.GetProperty("status").GetString());
        Assert.Equal(5, details.GetProperty("questionCount").GetInt32());
    }

    private sealed record Caller(HttpClient Client, Guid AccountId) : IDisposable
    {
        public void Dispose() => Client.Dispose();
    }

    private static string NewTitle() => $"Article {Guid.NewGuid():N}";

    private Task DrainAsync() => ApiFactory.DrainGenerationQueueAsync(Processor);

    private static List<GeneratedQuestion> ReplaceFirst(GeneratedQuestion question)
    {
        var set = FakeQuestionGenerator.ValidSet(5).ToList();
        set[0] = question;
        return set;
    }

    // Owned rows carry a real FK to the account table, so each test account is a row in asp_net_users; it has a model
    // key, as every account that generates must (BYOK).
    private Task<Guid> CreateAccountAsync() => api.CreateAccountRowWithApiKeyAsync();

    // A registered, logged-in client of the given app, plus its account id for assertions through the barrier.
    private async Task<Caller> CreateCallerAsync(WebApplicationFactory<Program> app)
    {
        var email = ApiFactory.NewEmail();
        var client = app.CreateClient();
        using (var register = await client.PostAsJsonAsync("/api/auth/register", new { email, password = ApiFactory.Password }))
        {
            register.EnsureSuccessStatusCode();
        }
        using var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = ApiFactory.Password });
        login.EnsureSuccessStatusCode();
        var tokens = await login.Content.ReadFromJsonAsync<AccessTokenResponse>()
            ?? throw new InvalidOperationException("Login returned no token response.");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        await using var db = api.CreateContext();
        var accountId = await db.Users.Where(a => a.Email == email).Select(a => a.Id).SingleAsync();
        // An account without a key could neither add nor retry (409 api-key-required).
        await api.SeedApiKeyAsync(accountId);
        return new Caller(client, accountId);
    }

    // An article written as its owner, as the add endpoint does.
    private Task<Guid> SeedArticleAsync(
        Guid accountId, string title, GenerationStatus status = GenerationStatus.Queued, DateTimeOffset? startedAt = null, int attempts = 0) =>
        api.SeedGenerationJobAsync(accountId, title, ArticleContent, startedAt ?? DateTimeOffset.UtcNow, status, startedAt, attempts);

    // A second worker completing the article with its own 3-question set. Synchronous: it runs inside a fake outcome.
    private void FinishAsAnotherWorker(Guid accountId, Guid articleId)
    {
        using var db = api.CreateContext(accountId);
        var article = db.Articles.Single(a => a.Id == articleId);
        foreach (var (question, index) in FakeQuestionGenerator.ValidSet(3).Select((q, i) => (q, i)))
        {
            article.Questions.Add(new Question
            {
                Position = index + 1,
                Text = question.Text,
                Options = question.Options.ToList(),
                CorrectOptionIndex = question.CorrectOptionIndex,
                CreatedAt = DateTimeOffset.UtcNow,
            });
        }
        article.GenerationStatus = GenerationStatus.Ready;
        article.GenerationError = null;
        article.UpdatedAt = DateTimeOffset.UtcNow;
        db.SaveChanges();
    }

    private async Task<Article> LoadAsync(Guid accountId, Guid articleId)
    {
        await using var db = api.CreateContext(accountId);
        return await db.Articles.AsNoTracking().SingleAsync(a => a.Id == articleId);
    }

    private async Task<List<Question>> QuestionsAsync(Guid accountId, Guid articleId)
    {
        await using var db = api.CreateContext(accountId);
        return await db.Questions.AsNoTracking().Where(q => q.ArticleId == articleId).OrderBy(q => q.Position).ToListAsync();
    }
}
