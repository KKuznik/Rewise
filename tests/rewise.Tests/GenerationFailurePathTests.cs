using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using rewise.Data;
using rewise.Generation;
using Xunit;

namespace rewise.Tests;

// The generator failing outside its own domain: an unexpected exception, a timeout and a host shutdown mid-call.
// The oracle is the guardrail (PRD + CLAUDE.md), not the processor's code: the pasted content stays, the article ends
// Failed or Ready, and retries stop at MaxAttempts. State is read from the database through the owner's barrier.
// Each test gets a host whose clock it moves by hand, so a lease can pass without rewriting rows.
public sealed class GenerationFailurePathTests(ApiFactory api) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private const string ArticleContent = "The pasted article text; a failing generator must never change it.";

    private readonly MutableTimeProvider _clock = new(DateTimeOffset.UtcNow);

    private WebApplicationFactory<Program>? _host;

    // The fake, the processor and the options all come from this test's host: each host has its own singletons.
    private WebApplicationFactory<Program> Host => _host ?? throw new InvalidOperationException("The host is not initialised.");

    private FakeQuestionGenerator Fake => Host.Services.GetRequiredService<FakeQuestionGenerator>();

    private GenerationProcessor Processor => Host.Services.GetRequiredService<GenerationProcessor>();

    private GenerationOptions Settings => Host.Services.GetRequiredService<IOptions<GenerationOptions>>().Value;

    // Anything an earlier test left queued is processed (unscripted, so it succeeds) before this test seeds its own.
    public Task InitializeAsync()
    {
        _host = api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(_clock))));
        return DrainAsync();
    }

    public async Task DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_non_domain_exception_is_retried_once_then_fails_with_content_kept()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        Fake.ScriptAsync(title,
            FakeQuestionGenerator.Throw(new InvalidOperationException("A bug in the generator.")),
            FakeQuestionGenerator.Throw(new InvalidOperationException("A bug in the generator.")));
        var id = await SeedArticleAsync(owner, title);

        Assert.True(await Processor.ProcessNextAsync(CancellationToken.None));

        // Treated as Transient: back in the queue with one attempt used, no category yet.
        var requeued = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Queued, requeued.GenerationStatus);
        Assert.Equal(1, requeued.GenerationAttempts);
        Assert.Null(requeued.GenerationError);
        Assert.Empty(await QuestionsAsync(owner, id));

        Assert.True(await Processor.ProcessNextAsync(CancellationToken.None));

        var failed = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Failed, failed.GenerationStatus);
        Assert.Equal("Transient", failed.GenerationError);
        Assert.Equal(2, failed.GenerationAttempts);
        Assert.Equal(ArticleContent, failed.Content);
        Assert.Empty(await QuestionsAsync(owner, id));
        Assert.Equal(2, Fake.CallsFor(title));
    }

    [Fact]
    public async Task A_timeout_cancellation_not_requested_by_the_host_counts_as_transient()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        // What an HTTP client timeout looks like: a cancellation the caller's token never asked for.
        Fake.ScriptAsync(title,
            FakeQuestionGenerator.Throw(new TaskCanceledException("The model call timed out.")),
            FakeQuestionGenerator.Throw(new TaskCanceledException("The model call timed out.")));
        var id = await SeedArticleAsync(owner, title);
        using var cts = new CancellationTokenSource();

        // The exception does not escape: the call returns normally.
        Assert.True(await Processor.ProcessNextAsync(cts.Token));

        var requeued = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Queued, requeued.GenerationStatus);
        Assert.Equal(1, requeued.GenerationAttempts);
        Assert.Null(requeued.GenerationError);
        Assert.Empty(await QuestionsAsync(owner, id));

        Assert.True(await Processor.ProcessNextAsync(cts.Token));

        var failed = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Failed, failed.GenerationStatus);
        Assert.Equal("Transient", failed.GenerationError);
        Assert.Equal(2, failed.GenerationAttempts);
        Assert.Equal(ArticleContent, failed.Content);
        Assert.Empty(await QuestionsAsync(owner, id));
        Assert.Equal(2, Fake.CallsFor(title));
    }

    [Fact]
    public async Task A_host_shutdown_mid_call_leaves_generating_until_the_lease_then_finishes()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        // A gate, not HangUntilCancelled: its Entered signal says the call is in flight, without a fixed delay.
        var gate = FakeQuestionGenerator.Gate();
        Fake.ScriptAsync(title, gate.Outcome);
        var id = await SeedArticleAsync(owner, title);
        using var cts = new CancellationTokenSource();

        var call = Processor.ProcessNextAsync(cts.Token);
        await gate.Entered;
        cts.Cancel();

        // The host is stopping: the cancellation propagates instead of being recorded as a failure.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);

        var interrupted = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Generating, interrupted.GenerationStatus);
        Assert.Equal(1, interrupted.GenerationAttempts);
        Assert.Null(interrupted.GenerationError);
        Assert.Equal(ArticleContent, interrupted.Content);
        Assert.Empty(await QuestionsAsync(owner, id));

        // Within the lease the claim stands: nothing is taken and the row is untouched.
        Assert.False(await Processor.ProcessNextAsync(CancellationToken.None));
        var stillClaimed = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Generating, stillClaimed.GenerationStatus);
        Assert.Equal(1, stillClaimed.GenerationAttempts);
        Assert.Equal(1, Fake.CallsFor(title));

        _clock.Advance(TimeSpan.FromMinutes(Settings.LeaseMinutes + 1));

        // Past the lease the abandoned job is picked up again and, with an attempt left, finishes.
        Assert.True(await Processor.ProcessNextAsync(CancellationToken.None));

        var ready = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Ready, ready.GenerationStatus);
        Assert.Equal(2, ready.GenerationAttempts);
        Assert.Null(ready.GenerationError);
        Assert.Equal(ArticleContent, ready.Content);
        Assert.Equal(5, (await QuestionsAsync(owner, id)).Count);
        Assert.Equal(2, Fake.CallsFor(title));
    }

    private static string NewTitle() => $"Article {Guid.NewGuid():N}";

    private async Task DrainAsync()
    {
        // Bounded, so a processor that keeps finding work fails the test instead of hanging it.
        for (var i = 0; i < 100; i++)
        {
            if (!await Processor.ProcessNextAsync(CancellationToken.None))
            {
                return;
            }
        }
        throw new InvalidOperationException("The generation queue did not drain.");
    }

    // Owned rows carry a real FK to the account table, so each test account is a row in asp_net_users.
    private async Task<Guid> CreateAccountAsync()
    {
        await using var db = api.CreateContext();
        var email = ApiFactory.NewEmail();
        var account = new Account { Id = Guid.NewGuid(), UserName = email, Email = email };
        db.Users.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }

    // A queued article written as its owner, as the add endpoint does, stamped with the test's clock.
    private async Task<Guid> SeedArticleAsync(Guid accountId, string title)
    {
        var at = _clock.GetUtcNow();
        await using var db = api.CreateContext(accountId);
        var article = new Article
        {
            Title = title,
            Content = ArticleContent,
            GenerationStatus = GenerationStatus.Queued,
            GenerationAttempts = 0,
            CreatedAt = at,
            UpdatedAt = at,
        };
        db.Articles.Add(article);
        await db.SaveChangesAsync();
        return article.Id;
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
