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

    [Fact]
    public async Task Parallel_pickups_of_one_article_call_the_model_once()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        // Only the first call is gated; a second claimer would get the unscripted success and show up in CallsFor.
        // What this pins is the row-version check on the claim. The in-memory IsClaimable re-check after loading
        // covers a narrower window (picked before the winner's claim, loaded after it) that this race does not reach.
        var gate = FakeQuestionGenerator.Gate();
        Fake.ScriptAsync(title, gate.Outcome);
        var id = await SeedArticleAsync(owner, title);

        // Every call is built first and waits on one start gate, so all of them race for the same queued row.
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var processor = Processor;
        var calls = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(async () =>
            {
                await start.Task;
                return await processor.ProcessNextAsync(CancellationToken.None);
            }))
            .ToList();
        start.SetResult();

        await gate.Entered.WaitAsync(WaitLimit);

        // The seven losers finish while the winner is still held mid-call: a dropped claim, a stale read or an empty queue.
        var pending = calls.ToList();
        while (pending.Count > 1)
        {
            var finished = await Task.WhenAny(pending).WaitAsync(WaitLimit);
            pending.Remove(finished);
        }
        Assert.False(pending[0].IsCompleted);

        gate.Release(FakeQuestionGenerator.ValidSet(5));
        await Task.WhenAll(calls).WaitAsync(WaitLimit);

        // No call threw; whether a loser saw the job (true) or an empty queue (false) depends on timing.
        Assert.All(calls, call => Assert.Equal(TaskStatus.RanToCompletion, call.Status));
        Assert.Equal(1, Fake.CallsFor(title));
        var ready = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Ready, ready.GenerationStatus);
        Assert.Equal(1, ready.GenerationAttempts);
        Assert.Null(ready.GenerationError);
        Assert.Equal(ArticleContent, ready.Content);
        var questions = await QuestionsAsync(owner, id);
        Assert.Equal(Enumerable.Range(1, 5), questions.Select(q => q.Position));
    }

    [Fact]
    public async Task A_lease_takeover_keeps_only_the_second_set_when_the_first_call_returns_late()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        var gate = FakeQuestionGenerator.Gate();
        Fake.ScriptAsync(title, gate.Outcome);
        Fake.Script(title, FakeQuestionGenerator.Return(TakeoverSet(5)));
        var id = await SeedArticleAsync(owner, title);

        // A claims the article and is held mid-call.
        var first = Processor.ProcessNextAsync(CancellationToken.None);
        await gate.Entered.WaitAsync(WaitLimit);

        // A's lease runs out: B takes the job over and finishes it with its own set.
        _clock.Advance(TimeSpan.FromMinutes(Settings.LeaseMinutes + 1));
        Assert.True(await Processor.ProcessNextAsync(CancellationToken.None).WaitAsync(WaitLimit));
        Assert.Equal(2, Fake.CallsFor(title));

        // A's answer arrives late: it is dropped without overwriting or adding to B's set.
        gate.Release(FakeQuestionGenerator.ValidSet(5));
        Assert.True(await first.WaitAsync(WaitLimit));

        var ready = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Ready, ready.GenerationStatus);
        Assert.Equal(2, ready.GenerationAttempts);
        Assert.Null(ready.GenerationError);
        Assert.Equal(ArticleContent, ready.Content);
        var questions = await QuestionsAsync(owner, id);
        Assert.Equal(Enumerable.Range(1, 5), questions.Select(q => q.Position));
        Assert.All(questions, q => Assert.StartsWith(TakeoverQuestionPrefix, q.Text));
        Assert.Equal(2, Fake.CallsFor(title));
    }

    [Fact]
    public async Task A_late_success_after_an_exhausted_takeover_failed_the_article_is_discarded()
    {
        // Accepted behaviour, pinned on purpose rather than required by the PRD: the paid late answer is thrown away,
        // but the content stays and the owner still has "Try again".
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        var gate = FakeQuestionGenerator.Gate();
        Fake.ScriptAsync(title, gate.Outcome);
        var id = await SeedArticleAsync(owner, title, attempts: Settings.MaxAttempts - 1);

        // A takes the last attempt and is held mid-call.
        var first = Processor.ProcessNextAsync(CancellationToken.None);
        await gate.Entered.WaitAsync(WaitLimit);

        // Past the lease, B finds every attempt used and fails the article without another call.
        _clock.Advance(TimeSpan.FromMinutes(Settings.LeaseMinutes + 1));
        Assert.True(await Processor.ProcessNextAsync(CancellationToken.None).WaitAsync(WaitLimit));
        var failed = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Failed, failed.GenerationStatus);
        Assert.Equal("Transient", failed.GenerationError);
        Assert.Equal(1, Fake.CallsFor(title));

        // A's success arrives after the failure was recorded: it is dropped, the failure stands.
        gate.Release(FakeQuestionGenerator.ValidSet(5));
        Assert.True(await first.WaitAsync(WaitLimit));

        var final = await LoadAsync(owner, id);
        Assert.Equal(GenerationStatus.Failed, final.GenerationStatus);
        Assert.Equal("Transient", final.GenerationError);
        Assert.Equal(Settings.MaxAttempts, final.GenerationAttempts);
        Assert.Equal(ArticleContent, final.Content);
        Assert.Empty(await QuestionsAsync(owner, id));
        Assert.Equal(1, Fake.CallsFor(title));
    }

    // Bounds every wait on a signal or a call, so a bug fails the test instead of hanging it.
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(30);

    private const string TakeoverQuestionPrefix = "Takeover question";

    // A set told apart from ValidSet by its question text; options are shuffled on save, the text is not.
    private static IReadOnlyList<GeneratedQuestion> TakeoverSet(int count) =>
        Enumerable.Range(1, count)
            .Select(n => new GeneratedQuestion($"{TakeoverQuestionPrefix} {n}?", [$"Yes {n}", $"No {n}a", $"No {n}b", $"No {n}c"], 0))
            .ToList();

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
    // attempts > 0 is an automatic retry waiting in the queue (RetryDelaySeconds is 0 in tests, so it is claimable at once).
    private async Task<Guid> SeedArticleAsync(Guid accountId, string title, int attempts = 0)
    {
        var at = _clock.GetUtcNow();
        await using var db = api.CreateContext(accountId);
        var article = new Article
        {
            Title = title,
            Content = ArticleContent,
            GenerationStatus = GenerationStatus.Queued,
            GenerationAttempts = attempts,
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
