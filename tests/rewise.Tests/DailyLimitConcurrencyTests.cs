using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using rewise.Articles;
using rewise.Data;
using Xunit;

namespace rewise.Tests;

// Pins the daily generation limit under concurrency: requests of one account released together must never
// accept more than the limit allows. Exact counts on purpose — the outcome is deterministic once the check
// and the write cannot interleave, and any interleaving that lets an extra request through fails the test.
public sealed class DailyLimitConcurrencyTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const int ParallelRequests = 10;

    private ArticleOptions Limits => api.Services.GetRequiredService<IOptions<ArticleOptions>>().Value;

    [Fact]
    public async Task Parallel_adds_one_below_the_limit_accept_exactly_one()
    {
        using var caller = await api.CreateCallerWithApiKeyAsync();
        var seeded = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready);
        await api.SeedRequestsAsync(caller.AccountId, seeded, Limits.DailyGenerationLimit - 1, DateTimeOffset.UtcNow.AddHours(-1));

        var statuses = await SendTogetherAsync(caller, Enumerable.Range(0, ParallelRequests).Select(_ => AddRequest()));

        AssertStatuses(statuses, HttpStatusCode.Created, expectedAccepted: 1);
        await using var db = api.CreateContext(caller.AccountId);
        Assert.Equal(1, await db.Articles.CountAsync(a => a.Id != seeded));
        Assert.Equal(Limits.DailyGenerationLimit, await CountInWindowAsync(db));
    }

    [Fact]
    public async Task Parallel_retries_of_different_articles_one_below_the_limit_accept_exactly_one()
    {
        using var caller = await api.CreateCallerWithApiKeyAsync();
        var failed = new List<Guid>();
        for (var i = 0; i < ParallelRequests; i++)
        {
            failed.Add(await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Failed));
        }
        await api.SeedRequestsAsync(caller.AccountId, failed[0], Limits.DailyGenerationLimit - 1, DateTimeOffset.UtcNow.AddHours(-1));

        var statuses = await SendTogetherAsync(caller, failed.Select(RetryRequest));

        AssertStatuses(statuses, HttpStatusCode.Accepted, expectedAccepted: 1);
        await using var db = api.CreateContext(caller.AccountId);
        Assert.Equal(1, await db.Articles.CountAsync(a => a.GenerationStatus == GenerationStatus.Queued));
        Assert.Equal(ParallelRequests - 1, await db.Articles.CountAsync(a => a.GenerationStatus == GenerationStatus.Failed));
        Assert.Equal(Limits.DailyGenerationLimit, await CountInWindowAsync(db));
    }

    [Fact]
    public async Task Parallel_adds_from_zero_accept_exactly_the_limit()
    {
        using var caller = await api.CreateCallerWithApiKeyAsync();
        const int over = 5;
        var limit = Limits.DailyGenerationLimit;

        var statuses = await SendTogetherAsync(caller, Enumerable.Range(0, limit + over).Select(_ => AddRequest()));

        AssertStatuses(statuses, HttpStatusCode.Created, expectedAccepted: limit);
        await using var db = api.CreateContext(caller.AccountId);
        Assert.Equal(limit, await db.Articles.CountAsync());
        Assert.Equal(limit, await CountInWindowAsync(db));
    }

    [Fact]
    public async Task Parallel_adds_and_retries_one_below_the_limit_accept_exactly_one_in_total()
    {
        using var caller = await api.CreateCallerWithApiKeyAsync();
        var failed = new List<Guid>();
        for (var i = 0; i < ParallelRequests / 2; i++)
        {
            failed.Add(await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Failed));
        }
        await api.SeedRequestsAsync(caller.AccountId, failed[0], Limits.DailyGenerationLimit - 1, DateTimeOffset.UtcNow.AddHours(-1));

        var requests = failed.Select(RetryRequest).Concat(Enumerable.Range(0, ParallelRequests / 2).Select(_ => AddRequest()));
        var statuses = await SendTogetherAsync(caller, requests);

        var accepted = statuses.Count(s => s is HttpStatusCode.Created or HttpStatusCode.Accepted);
        Assert.True(accepted == 1 && statuses.Count(s => s == HttpStatusCode.TooManyRequests) == statuses.Count - 1,
            $"Expected 1 accepted (201 or 202) and the rest 429, got {accepted} accepted: {Histogram(statuses)}.");
        await using var db = api.CreateContext(caller.AccountId);
        var newArticles = await db.Articles.CountAsync(a => !failed.Contains(a.Id));
        var requeued = await db.Articles.CountAsync(a => failed.Contains(a.Id) && a.GenerationStatus == GenerationStatus.Queued);
        Assert.Equal(1, newArticles + requeued);
        Assert.Equal(Limits.DailyGenerationLimit, await CountInWindowAsync(db));
    }

    // Far below the limit, so only the article's row version decides: one retry wins, the others are a 409 that uses no slot.
    [Fact]
    public async Task Parallel_retries_of_one_article_accept_exactly_one_and_log_one_request()
    {
        using var caller = await api.CreateCallerWithApiKeyAsync();
        var article = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Failed);

        var statuses = await SendTogetherAsync(caller, Enumerable.Range(0, ParallelRequests).Select(_ => RetryRequest(article)));

        var accepted = statuses.Count(s => s == HttpStatusCode.Accepted);
        Assert.True(accepted == 1 && statuses.Count(s => s == HttpStatusCode.Conflict) == statuses.Count - 1,
            $"Expected 1 × 202 and {statuses.Count - 1} × 409, got {accepted} accepted: {Histogram(statuses)}.");
        await using var db = api.CreateContext(caller.AccountId);
        Assert.Equal(GenerationStatus.Queued, (await db.Articles.SingleAsync()).GenerationStatus);
        Assert.Equal(1, await CountInWindowAsync(db));
    }

    private HttpRequestMessage AddRequest() =>
        new(HttpMethod.Post, "/api/articles")
        {
            Content = JsonContent.Create(new { content = Content(Limits.MinContentLength) }),
        };

    private static HttpRequestMessage RetryRequest(Guid articleId) =>
        new(HttpMethod.Post, $"/api/articles/{articleId}/retry");

    // Every request is built first and waits on one gate, so all of them reach the endpoint together.
    private static async Task<List<HttpStatusCode>> SendTogetherAsync(Caller caller, IEnumerable<HttpRequestMessage> requests)
    {
        var built = requests.ToList();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sends = built
            .Select(request => Task.Run(async () =>
            {
                await gate.Task;
                using (request)
                {
                    using var response = await caller.Client.SendAsync(request);
                    return response.StatusCode;
                }
            }))
            .ToList();

        gate.SetResult();
        return [.. await Task.WhenAll(sends)];
    }

    private static void AssertStatuses(IReadOnlyCollection<HttpStatusCode> statuses, HttpStatusCode acceptedStatus, int expectedAccepted)
    {
        var accepted = statuses.Count(s => s == acceptedStatus);
        var rejected = statuses.Count(s => s == HttpStatusCode.TooManyRequests);
        Assert.True(accepted == expectedAccepted && rejected == statuses.Count - expectedAccepted,
            $"Expected {expectedAccepted} × {(int)acceptedStatus} and {statuses.Count - expectedAccepted} × 429, " +
            $"got {accepted} accepted: {Histogram(statuses)}.");
    }

    private static string Histogram(IEnumerable<HttpStatusCode> statuses) =>
        string.Join(", ", statuses.GroupBy(s => s).OrderBy(g => g.Key).Select(g => $"{(int)g.Key} × {g.Count()}"));

    // The caller's requests in the last 24 hours, as the endpoint counts them.
    private static Task<int> CountInWindowAsync(RewiseDbContext db)
    {
        var since = DateTimeOffset.UtcNow.AddHours(-24);
        return db.GenerationRequests.CountAsync(r => r.RequestedAt > since);
    }

    // Words separated by spaces, exactly `length` characters long, with no leading or trailing whitespace.
    private static string Content(int length)
    {
        const string words = "spaced repetition moves each review further out after a correct answer ";
        var text = string.Concat(Enumerable.Repeat(words, length / words.Length + 1))[..length];
        return text.TrimEnd().PadRight(length, 'x');
    }
}
