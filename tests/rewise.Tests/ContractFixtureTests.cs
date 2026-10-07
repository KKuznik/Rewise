using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using rewise.Data;
using rewise.Generation;
using Xunit;

namespace rewise.Tests;

// The responses the library, article and settings screens read, from the real API over a fixed state, pinned as the contract
// fixtures in web/src/testing/contract/ (ContractFixture). Fixed ids, titles and whole-second dates, so every run
// produces the same bytes; the two accounts' ids are random but never appear in a response.
// Account A holds the library matrix (a1…a9, listed newest first); account B holds the open session, because
// POST /api/sessions resumes an open session before it checks the pool, so A must have none to get the 409.
public sealed class ContractFixtureTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    // Articles a1…a9; tests of article N: b = post-add, c = later completed non-post-add, d = open.
    private static readonly Guid A1 = Fixed("a1"), A2 = Fixed("a2"), A3 = Fixed("a3"), A4 = Fixed("a4"), A5 = Fixed("a5"),
        A6 = Fixed("a6"), A7 = Fixed("a7"), A8 = Fixed("a8"), A9 = Fixed("a9");

    private static readonly int[] FiveQuestions = [1, 2, 3, 4, 5];

    // B's failed article whose key OpenAI rejected.
    private static readonly Guid FailedApiKey = Fixed("e4");

    // The tests of one class run one after another against one container, so the state is seeded once per factory.
    private static readonly ConditionalWeakTable<ApiFactory, Task<Accounts>> Seeded = new();

    private sealed record Accounts(Caller A, Caller B);

    [Fact]
    public async Task Article_list()
    {
        var accounts = await SeedOnceAsync();
        using var response = await accounts.A.Client.GetAsync("/api/articles");
        await ContractFixture.AssertMatchesAsync("articles-list.json", response, HttpStatusCode.OK);
    }

    [Fact]
    public async Task Article_details_ready()
    {
        var accounts = await SeedOnceAsync();
        using var response = await accounts.A.Client.GetAsync($"/api/articles/{A8}");
        await ContractFixture.AssertMatchesAsync("article-details-ready.json", response, HttpStatusCode.OK);
    }

    [Fact]
    public async Task Article_details_failed()
    {
        var accounts = await SeedOnceAsync();
        using var response = await accounts.A.Client.GetAsync($"/api/articles/{A3}");
        await ContractFixture.AssertMatchesAsync("article-details-failed.json", response, HttpStatusCode.OK);
    }

    [Fact]
    public async Task Session_shortage()
    {
        var accounts = await SeedOnceAsync();
        using var response = await accounts.A.Client.PostAsync("/api/sessions", content: null);
        await ContractFixture.AssertMatchesAsync("session-shortage.json", response, HttpStatusCode.Conflict);

        // Both hints of the shortage message must stay covered, or a regeneration could drop them silently.
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(body.RootElement.GetProperty("excludedArticles").GetInt32() > 0);
        Assert.True(body.RootElement.GetProperty("articlesAwaitingFirstTest").GetInt32() > 0);
    }

    [Fact]
    public async Task Open_session()
    {
        var accounts = await SeedOnceAsync();
        using var response = await accounts.B.Client.GetAsync("/api/sessions/open");
        await ContractFixture.AssertMatchesAsync("session-open.json", response, HttpStatusCode.OK);
    }

    // The settings screen's status of a saved key; the key row is seeded directly, as GET never decrypts it.
    [Fact]
    public async Task Api_key_status_set()
    {
        var accounts = await SeedOnceAsync();
        using var response = await accounts.A.Client.GetAsync("/api/settings/api-key");
        await ContractFixture.AssertMatchesAsync("api-key-status-set.json", response, HttpStatusCode.OK);
    }

    [Fact]
    public async Task Api_key_status_empty()
    {
        var accounts = await SeedOnceAsync();
        using var response = await accounts.B.Client.GetAsync("/api/settings/api-key");
        await ContractFixture.AssertMatchesAsync("api-key-status-empty.json", response, HttpStatusCode.OK);
    }

    // Add without a key (B has none): the 409 the add form and "Try again" tell apart from other 409s by `code`.
    [Fact]
    public async Task Article_api_key_required()
    {
        var accounts = await SeedOnceAsync();
        using var response = await accounts.B.Client.PostAsJsonAsync("/api/articles", new { content = new string('x', 600) });
        await ContractFixture.AssertMatchesAsync("article-api-key-required.json", response, HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Article_details_failed_api_key()
    {
        var accounts = await SeedOnceAsync();
        using var response = await accounts.B.Client.GetAsync($"/api/articles/{FailedApiKey}");
        await ContractFixture.AssertMatchesAsync("article-details-failed-api-key.json", response, HttpStatusCode.OK);
    }

    private Task<Accounts> SeedOnceAsync() => Seeded.GetValue(api, SeedAsync);

    private static async Task<Accounts> SeedAsync(ApiFactory api)
    {
        var a = await api.CreateCallerAsync();
        var id = a.AccountId;

        await api.SeedArticleAsync(id, GenerationStatus.Queued, Day(1), id: A1, title: "Queued");
        await api.SeedArticleAsync(id, GenerationStatus.Generating, Day(2), id: A2, title: "Generating");
        await api.SeedArticleAsync(id, GenerationStatus.Failed, Day(3), id: A3, title: "Failed");
        await api.SeedArticleAsync(id, GenerationStatus.Ready, Day(4), FiveQuestions, id: A4, title: "Ready, not tested");
        await api.SeedArticleAsync(id, GenerationStatus.Ready, Day(5), [1], id: A5, title: "Ready, one question, not tested");

        await api.SeedArticleAsync(id, GenerationStatus.Ready, Day(6), FiveQuestions, id: A6,
            title: "Ready, post-add test in progress");
        await api.SeedTestSessionAsync(id, A6, isPostAdd: true, Day(6, minute: 5), completedAt: null,
            correct: 0, incorrect: 0, id: Fixed("b6"));

        await api.SeedArticleAsync(id, GenerationStatus.Ready, Day(7), FiveQuestions, id: A7,
            title: "Ready, post-add test completed");
        await api.SeedTestSessionAsync(id, A7, isPostAdd: true, Day(7, minute: 5), Day(7, minute: 10),
            correct: 3, incorrect: 2, id: Fixed("b7"));

        await api.SeedArticleAsync(id, GenerationStatus.Ready, Day(8), FiveQuestions, Day(11), id: A8,
            title: "Excluded, tested again, test in progress");
        await api.SeedTestSessionAsync(id, A8, isPostAdd: true, Day(8, minute: 5), Day(8, minute: 10),
            correct: 2, incorrect: 3, id: Fixed("b8"));
        await api.SeedTestSessionAsync(id, A8, isPostAdd: false, Day(10), Day(10, minute: 10),
            correct: 4, incorrect: 1, id: Fixed("c8"));
        await api.SeedTestSessionAsync(id, A8, isPostAdd: false, Day(12), completedAt: null,
            correct: 0, incorrect: 0, id: Fixed("d8"));

        await api.SeedArticleAsync(id, GenerationStatus.Ready, Day(9), FiveQuestions, Day(11), id: A9,
            title: "Excluded, post-add test completed");
        await api.SeedTestSessionAsync(id, A9, isPostAdd: true, Day(9, minute: 5), Day(9, minute: 10),
            correct: 5, incorrect: 0, id: Fixed("b9"));

        // A's key, written as its owner with a fixed date; B has none.
        await using (var db = api.CreateContext(id))
        {
            db.AccountApiKeys.Add(new AccountApiKey { ProtectedKey = "not-a-real-ciphertext", Last4 = "abcd", UpdatedAt = Day(3) });
            await db.SaveChangesAsync();
        }

        var b = await api.CreateCallerAsync();
        await api.SeedArticleAsync(b.AccountId, GenerationStatus.Ready, Day(1), FiveQuestions, id: Fixed("e1"),
            title: "Ready, in the draw");
        await api.SeedTestSessionAsync(b.AccountId, Fixed("e1"), isPostAdd: true, Day(1, minute: 5), Day(1, minute: 10),
            correct: 5, incorrect: 0, id: Fixed("e2"));
        await api.SeedOpenSessionAsync(b.AccountId, Fixed("e3"), Fixed("e1"), Day(2));

        // B, not A: A's list is the library matrix fixture. Failed because OpenAI rejected the account's key.
        await api.SeedArticleAsync(b.AccountId, GenerationStatus.Failed, Day(4), id: FailedApiKey, title: "Failed, API key rejected");
        await using (var db = api.CreateContext(b.AccountId))
        {
            var failed = await db.Articles.SingleAsync(x => x.Id == FailedApiKey);
            failed.GenerationError = nameof(QuestionGenerationErrorCategory.ApiKeyRejected);
            failed.GenerationAttempts = 1;
            await db.SaveChangesAsync();
        }

        return new Accounts(a, b);
    }

    // 00000000-0000-0000-0000-0000000000a1 and alike: readable in a fixture and the same in every run.
    private static Guid Fixed(string suffix) => Guid.Parse($"00000000-0000-0000-0000-{suffix.PadLeft(12, '0')}");

    // October 2026 at 08:mm:00 UTC, whole seconds, so the dates read back from Postgres unchanged.
    private static DateTimeOffset Day(int day, int minute = 0) => new(2026, 10, day, 8, minute, 0, TimeSpan.Zero);
}
