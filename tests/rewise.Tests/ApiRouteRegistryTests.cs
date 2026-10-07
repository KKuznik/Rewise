using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using rewise.Data;
using Xunit;

namespace rewise.Tests;

// FR-003 against the full route list (test-plan risk #5): every /api route is classified in the registry below,
// a route the registry does not know fails the detector, and every route taking a resource id in its path is probed
// with two accounts: B calls it with A's id, gets 404, and no row of A or B changes.
public sealed class ApiRouteRegistryTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    public enum RouteKind
    {
        // Takes a resource id in the path: another account's id is a 404 and changes nothing (probed below).
        ForeignIdNotFound,
        // Takes no resource id: another account's rows neither appear nor count.
        CallerScoped,
        // Opts out of the token (AllowAnonymous); carries no resource id.
        Anonymous,
        // Acts only on the token's own user.
        CallerOnly,
    }

    // What the probe seeds as account A for a ForeignIdNotFound route; one probe run per resource.
    public enum ProbeResource
    {
        Article,
        ArticleTest,
        CrossLibrarySession,
    }

    // Patterns as RoutePattern.RawText reports them (a group route mapped at "" keeps the trailing slash).
    private static readonly ApiRoute[] Registry =
    [
        Route("POST", "/api/auth/register", RouteKind.Anonymous),
        Route("POST", "/api/auth/login", RouteKind.Anonymous),
        Route("POST", "/api/auth/refresh", RouteKind.Anonymous),
        Route("POST", "/api/auth/logout", RouteKind.CallerOnly),
        Route("GET", "/api/me", RouteKind.CallerScoped),
        Route("POST", "/api/articles/", RouteKind.CallerScoped),
        Route("GET", "/api/articles/", RouteKind.CallerScoped),
        ForeignId("GET", "/api/articles/{id:guid}", ProbeResource.Article),
        ForeignId("POST", "/api/articles/{id:guid}/retry", ProbeResource.Article),
        ForeignId("PUT", "/api/articles/{id:guid}/exclusion", ProbeResource.Article),
        ForeignId("POST", "/api/articles/{id:guid}/tests", ProbeResource.Article),
        Route("POST", "/api/sessions", RouteKind.CallerScoped),
        Route("GET", "/api/sessions/open", RouteKind.CallerScoped),
        ForeignId("GET", "/api/tests/{id:guid}", ProbeResource.ArticleTest, ProbeResource.CrossLibrarySession),
        ForeignId("POST", "/api/tests/{id:guid}/answers", ProbeResource.ArticleTest, ProbeResource.CrossLibrarySession),
        Route("GET", "/api/settings/api-key", RouteKind.CallerScoped),
        Route("PUT", "/api/settings/api-key", RouteKind.CallerScoped),
        Route("DELETE", "/api/settings/api-key", RouteKind.CallerScoped),
    ];

    public static TheoryData<string, string, ProbeResource> ForeignIdProbes
    {
        get
        {
            var data = new TheoryData<string, string, ProbeResource>();
            foreach (var route in Registry.Where(r => r.Kind == RouteKind.ForeignIdNotFound))
            {
                foreach (var resource in route.Resources)
                {
                    data.Add(route.Method, route.Pattern, resource);
                }
            }
            return data;
        }
    }

    [Fact]
    public void Every_registered_api_route_is_in_the_registry_and_nothing_else_is_mapped()
    {
        var mapped = api.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? new[] { "*" })
                .Select(method => (Method: method, Pattern: "/" + (e.RoutePattern.RawText ?? "").TrimStart('/'),
                    Anonymous: e.Metadata.GetMetadata<IAllowAnonymous>() is not null)))
            .ToList();
        var actual = mapped.Where(r => r.Pattern.StartsWith("/api", StringComparison.Ordinal))
            .Select(r => (r.Method, r.Pattern))
            .ToHashSet();
        var expected = Registry.Select(r => (r.Method, r.Pattern)).ToHashSet();

        var missing = actual.Except(expected).Order().ToList();
        var extra = expected.Except(actual).Order().ToList();
        Assert.True(missing.Count == 0 && extra.Count == 0,
            "The /api routes differ from the registry in ApiRouteRegistryTests." +
            (missing.Count > 0
                ? $"\nNot in the registry: {string.Join(", ", missing.Select(r => $"{r.Method} {r.Pattern}"))}" +
                  " — add an entry to the registry with its RouteKind; a route with {id} is ForeignIdNotFound" +
                  " and needs a ProbeResource the probe can seed."
                : "") +
            (extra.Count > 0
                ? $"\nIn the registry but not mapped: {string.Join(", ", extra.Select(r => $"{r.Method} {r.Pattern}"))}" +
                  " — remove the entry or fix its method or pattern."
                : ""));

        // CLAUDE.md: no top-level endpoint except /health, so nothing escapes the /api group and this registry.
        Assert.Equal(new[] { ("GET", "/health") }, mapped
            .Where(r => !r.Pattern.StartsWith("/api", StringComparison.Ordinal))
            .Select(r => (r.Method, r.Pattern)));

        // The kind is checked against the endpoint: a stray .AllowAnonymous() leaves the route without an account, so the
        // query filter still answers 404 and the probe alone would stay green (CLAUDE.md: IAllowAnonymous wins).
        var kinds = Registry.ToDictionary(r => (r.Method, r.Pattern), r => r.Kind);
        var wrongAnonymity = mapped
            .Where(r => kinds.TryGetValue((r.Method, r.Pattern), out var kind) && r.Anonymous != (kind == RouteKind.Anonymous))
            .Select(r => $"{r.Method} {r.Pattern} ({(r.Anonymous ? "anonymous" : "requires a token")}, registered as {kinds[(r.Method, r.Pattern)]})")
            .ToList();
        Assert.True(wrongAnonymity.Count == 0,
            "A route's AllowAnonymous metadata does not match its RouteKind: " + string.Join(", ", wrongAnonymity));
    }

    [Fact]
    public void Every_route_with_a_path_id_is_probed_and_only_those_are()
    {
        foreach (var route in Registry)
        {
            var hasPathId = route.Pattern.Contains('{');
            Assert.True(hasPathId == (route.Kind == RouteKind.ForeignIdNotFound),
                $"{route.Method} {route.Pattern}: a route takes a path id exactly when it is ForeignIdNotFound.");
            Assert.True((route.Kind == RouteKind.ForeignIdNotFound) == (route.Resources.Count > 0),
                $"{route.Method} {route.Pattern}: a ForeignIdNotFound route names at least one ProbeResource, others none.");
        }
    }

    [Theory]
    [MemberData(nameof(ForeignIdProbes))]
    public async Task Another_accounts_id_returns_404_and_changes_no_row(string method, string pattern, ProbeResource resource)
    {
        using var owner = await api.CreateCallerAsync();
        using var other = await api.CreateCallerAsync();
        var target = await SeedTargetAsync(owner.AccountId, method, pattern, resource);
        var before = await SnapshotAsync(owner.AccountId);

        using var request = new HttpRequestMessage(new HttpMethod(method), PathFor(pattern, target.Id))
        {
            Content = target.Body is null ? null : JsonContent.Create(target.Body),
        };
        using var response = await other.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        AssertUnchanged(before, await SnapshotAsync(owner.AccountId));
        await AssertNoRowsAsync(other.AccountId);
    }

    // G1: a foreign question in the body of an answer to one's own test is "not part of this test", like any other.
    [Fact]
    public async Task Another_accounts_question_in_an_answer_to_an_own_test_returns_400_and_saves_nothing()
    {
        using var owner = await api.CreateCallerAsync();
        using var other = await api.CreateCallerAsync();
        var ownerArticle = await api.SeedArticleAsync(owner.AccountId, GenerationStatus.Ready, questionPositions: [1, 2]);
        var ownerTest = await api.SeedTestSessionAsync(owner.AccountId, ownerArticle, isPostAdd: true, DateTimeOffset.UtcNow,
            completedAt: null, correct: 0, incorrect: 0);
        var ownerQuestion = await FirstQuestionAsync(owner.AccountId, ownerTest);
        var otherArticle = await api.SeedArticleAsync(other.AccountId, GenerationStatus.Ready, questionPositions: [1, 2]);
        var otherTest = await api.SeedTestSessionAsync(other.AccountId, otherArticle, isPostAdd: true, DateTimeOffset.UtcNow,
            completedAt: null, correct: 0, incorrect: 0);
        var ownerBefore = await SnapshotAsync(owner.AccountId);
        var otherBefore = await SnapshotAsync(other.AccountId);

        using var response = await other.Client.PostAsJsonAsync($"/api/tests/{otherTest}/answers",
            new { questionId = ownerQuestion, selectedOptionIndex = 0 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Contains("questionId", problem.Errors.Keys);
        var ownerAfter = await SnapshotAsync(owner.AccountId);
        var otherAfter = await SnapshotAsync(other.AccountId);
        AssertUnchanged(ownerBefore, ownerAfter);
        AssertUnchanged(otherBefore, otherAfter);
        Assert.Empty(ownerAfter.Answers);
        Assert.Empty(otherAfter.Answers);
    }

    // G3: an attacker with no data sees no open session and gets a session start counted on its own empty library.
    [Fact]
    public async Task An_account_without_data_neither_sees_nor_draws_from_another_accounts_sessions()
    {
        using var owner = await api.CreateCallerAsync();
        using var other = await api.CreateCallerAsync();
        var article = await api.SeedQualifyingArticleAsync(owner.AccountId);
        await api.SeedQualifyingArticleAsync(owner.AccountId);
        var session = await api.SeedOpenSessionAsync(owner.AccountId, Guid.NewGuid(), article, DateTimeOffset.UtcNow);
        var before = await SnapshotAsync(owner.AccountId);

        using var open = await other.Client.GetAsync("/api/sessions/open");
        using var start = await other.Client.PostAsync("/api/sessions", content: null);

        Assert.Equal(HttpStatusCode.NoContent, open.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, start.StatusCode);
        using (var json = await JsonDocument.ParseAsync(await start.Content.ReadAsStreamAsync()))
        {
            Assert.Equal(0, json.RootElement.GetProperty("availableQuestions").GetInt32());
            Assert.Equal(0, json.RootElement.GetProperty("articlesAwaitingFirstTest").GetInt32());
        }

        var after = await SnapshotAsync(owner.AccountId);
        AssertUnchanged(before, after);
        var ownerSession = Assert.Single(after.TestSessions, s => s.ArticleId is null);
        Assert.Equal(session, ownerSession.Id);
        Assert.Null(ownerSession.CompletedAt);
        await AssertNoRowsAsync(other.AccountId);
    }

    // G4: the 404 for another account's article carries nothing of it.
    [Fact]
    public async Task Another_accounts_article_details_return_404_without_its_title_or_content()
    {
        using var owner = await api.CreateCallerAsync();
        using var other = await api.CreateCallerAsync();
        var title = $"Private title {Guid.NewGuid():N}";
        var article = await api.SeedArticleAsync(owner.AccountId, GenerationStatus.Ready, questionPositions: [1, 2],
            title: title);

        using var response = await other.Client.GetAsync($"/api/articles/{article}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(title, body, StringComparison.Ordinal);
        Assert.DoesNotContain(ApiFactory.SeededContent, body, StringComparison.Ordinal);
    }

    // A's resource in a state where the owner's call would change something, and the body the owner would send.
    // A ForeignIdNotFound route the probe cannot seed fails here, so a new {id} route cannot enter the registry unprobed.
    private async Task<ProbeTarget> SeedTargetAsync(Guid owner, string method, string pattern, ProbeResource resource)
    {
        switch ((method, pattern, resource))
        {
            case ("GET", "/api/articles/{id:guid}", ProbeResource.Article):
            case ("POST", "/api/articles/{id:guid}/tests", ProbeResource.Article):
                return new(await api.SeedArticleAsync(owner, GenerationStatus.Ready, questionPositions: [1, 2, 3]), null);
            case ("POST", "/api/articles/{id:guid}/retry", ProbeResource.Article):
                return new(await api.SeedArticleAsync(owner, GenerationStatus.Failed), null);
            case ("PUT", "/api/articles/{id:guid}/exclusion", ProbeResource.Article):
                return new(await api.SeedArticleAsync(owner, GenerationStatus.Ready, questionPositions: [1, 2, 3]),
                    new { excluded = true });
            case ("GET", "/api/tests/{id:guid}", _):
                return new(await SeedOpenTestAsync(owner, resource), null);
            case ("POST", "/api/tests/{id:guid}/answers", _):
                var test = await SeedOpenTestAsync(owner, resource);
                return new(test, new { questionId = await FirstQuestionAsync(owner, test), selectedOptionIndex = 0 });
            default:
                throw new InvalidOperationException(
                    $"The probe cannot seed {resource} for {method} {pattern}: add a case to SeedTargetAsync.");
        }
    }

    // An open test with frozen questions and no answers: of an article, or a cross-library session (article_id null).
    private async Task<Guid> SeedOpenTestAsync(Guid owner, ProbeResource resource)
    {
        switch (resource)
        {
            case ProbeResource.ArticleTest:
                var article = await api.SeedArticleAsync(owner, GenerationStatus.Ready, questionPositions: [1, 2, 3]);
                return await api.SeedTestSessionAsync(owner, article, isPostAdd: true, DateTimeOffset.UtcNow,
                    completedAt: null, correct: 0, incorrect: 0);
            case ProbeResource.CrossLibrarySession:
                var qualifying = await api.SeedQualifyingArticleAsync(owner);
                return await api.SeedOpenSessionAsync(owner, Guid.NewGuid(), qualifying, DateTimeOffset.UtcNow);
            default:
                throw new InvalidOperationException($"{resource} is not a test.");
        }
    }

    private async Task<Guid> FirstQuestionAsync(Guid accountId, Guid testId)
    {
        await using var db = api.CreateContext(accountId);
        return await db.TestSessionQuestions
            .Where(q => q.TestSessionId == testId)
            .OrderBy(q => q.Position)
            .Select(q => q.QuestionId)
            .FirstAsync();
    }

    private static string PathFor(string pattern, Guid id)
    {
        var path = Regex.Replace(pattern, @"\{id(:[^}]*)?\}", id.ToString());
        Assert.DoesNotContain("{", path);
        return path;
    }

    // Every owned row of the account through the barrier, by its meaningful columns; Version is xmin, so any update shows.
    private async Task<Snapshot> SnapshotAsync(Guid accountId)
    {
        await using var db = api.CreateContext(accountId);
        return new Snapshot(
            await db.Articles.OrderBy(a => a.Id)
                .Select(a => new ArticleRow(a.Id, a.GenerationStatus, a.GenerationAttempts, a.GenerationError,
                    a.ExcludedFromDrawAt, a.UpdatedAt, a.Version))
                .ToListAsync(),
            await db.Questions.OrderBy(q => q.Id)
                .Select(q => new QuestionRow(q.Id, q.ArticleId, q.Position))
                .ToListAsync(),
            await db.GenerationRequests.OrderBy(r => r.Id)
                .Select(r => new GenerationRequestRow(r.Id, r.ArticleId, r.Kind, r.RequestedAt))
                .ToListAsync(),
            await db.TestSessions.OrderBy(s => s.Id)
                .Select(s => new TestSessionRow(s.Id, s.ArticleId, s.IsPostAdd, s.UpdatedAt, s.CompletedAt, s.Version))
                .ToListAsync(),
            await db.TestSessionQuestions.OrderBy(q => q.Id)
                .Select(q => new TestSessionQuestionRow(q.Id, q.TestSessionId, q.QuestionId, q.Position))
                .ToListAsync(),
            await db.Answers.OrderBy(a => a.Id)
                .Select(a => new AnswerRow(a.Id, a.TestSessionId, a.QuestionId, a.SelectedOptionIndex))
                .ToListAsync());
    }

    private static void AssertUnchanged(Snapshot before, Snapshot after)
    {
        Assert.Equal(before.Articles, after.Articles);
        Assert.Equal(before.Questions, after.Questions);
        Assert.Equal(before.GenerationRequests, after.GenerationRequests);
        Assert.Equal(before.TestSessions, after.TestSessions);
        Assert.Equal(before.TestSessionQuestions, after.TestSessionQuestions);
        Assert.Equal(before.Answers, after.Answers);
    }

    private async Task AssertNoRowsAsync(Guid accountId)
    {
        await using var db = api.CreateContext(accountId);
        Assert.False(await db.Articles.AnyAsync());
        Assert.False(await db.Questions.AnyAsync());
        Assert.False(await db.GenerationRequests.AnyAsync());
        Assert.False(await db.TestSessions.AnyAsync());
        Assert.False(await db.TestSessionQuestions.AnyAsync());
        Assert.False(await db.Answers.AnyAsync());
    }

    private static ApiRoute Route(string method, string pattern, RouteKind kind) => new(method, pattern, kind, []);

    private static ApiRoute ForeignId(string method, string pattern, params ProbeResource[] resources) =>
        new(method, pattern, RouteKind.ForeignIdNotFound, resources);

    private sealed record ApiRoute(string Method, string Pattern, RouteKind Kind, IReadOnlyList<ProbeResource> Resources);

    private sealed record ProbeTarget(Guid Id, object? Body);

    private sealed record Snapshot(
        List<ArticleRow> Articles, List<QuestionRow> Questions, List<GenerationRequestRow> GenerationRequests,
        List<TestSessionRow> TestSessions, List<TestSessionQuestionRow> TestSessionQuestions, List<AnswerRow> Answers);

    private sealed record ArticleRow(
        Guid Id, GenerationStatus Status, int Attempts, string? Error, DateTimeOffset? ExcludedFromDrawAt,
        DateTimeOffset UpdatedAt, uint Version);

    private sealed record QuestionRow(Guid Id, Guid ArticleId, int Position);

    private sealed record GenerationRequestRow(Guid Id, Guid ArticleId, GenerationRequestKind Kind, DateTimeOffset RequestedAt);

    private sealed record TestSessionRow(
        Guid Id, Guid? ArticleId, bool IsPostAdd, DateTimeOffset UpdatedAt, DateTimeOffset? CompletedAt, uint Version);

    private sealed record TestSessionQuestionRow(Guid Id, Guid TestSessionId, Guid QuestionId, int Position);

    private sealed record AnswerRow(Guid Id, Guid TestSessionId, Guid QuestionId, int SelectedOptionIndex);
}
