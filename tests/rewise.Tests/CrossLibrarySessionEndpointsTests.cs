using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using rewise.Data;
using rewise.Sessions;
using Xunit;

namespace rewise.Tests;

// Pins the cross-library session over HTTP (FR-009): the pool (Ready articles in the draw with a completed post-add
// test, FR-006), the threshold with its counters, start, resume and the start race, answers that are never post-add, and FR-003.
// Sessions:QuestionCount is the default 10; every seeded article has 5 questions.
public sealed class CrossLibrarySessionEndpointsTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const int SessionSize = 10;

    [Fact]
    public async Task Start_below_the_threshold_returns_409_with_the_missing_count()
    {
        using var caller = await api.CreateCallerAsync();
        await SeedQualifyingArticleAsync(caller);

        using var response = await StartSessionAsync(caller);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var counters = await ReadCountersAsync(response);
        Assert.Equal(SessionSize, counters.Required);
        Assert.Equal(5, counters.Available);
        Assert.Equal(5, counters.Missing);
        Assert.Equal(0, counters.AwaitingFirstTest);
        Assert.Equal(0, counters.Excluded);

        await using var db = api.CreateContext(caller.AccountId);
        Assert.False(await db.TestSessions.AnyAsync(s => s.ArticleId == null));
        Assert.Equal(1, await db.TestSessions.CountAsync());
    }

    [Fact]
    public async Task Articles_without_a_completed_post_add_test_are_not_in_the_pool()
    {
        using var caller = await api.CreateCallerAsync();
        await SeedQualifyingArticleAsync(caller);
        // Ready, never tested: waits for its first test.
        await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        // Ready, post-add test started but not finished: still waits for its first test.
        var interrupted = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        await api.SeedTestSessionAsync(caller.AccountId, interrupted, isPostAdd: true, DateTimeOffset.UtcNow, completedAt: null,
            correct: 1, incorrect: 0);
        // Not Ready: counted nowhere, not even with a completed post-add test.
        await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Queued);
        var failed = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Failed, questionPositions: [1, 2, 3, 4, 5]);
        await api.SeedTestSessionAsync(caller.AccountId, failed, isPostAdd: true, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
            correct: 0, incorrect: 0);

        using var response = await StartSessionAsync(caller);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var counters = await ReadCountersAsync(response);
        Assert.Equal(5, counters.Available);
        Assert.Equal(5, counters.Missing);
        Assert.Equal(2, counters.AwaitingFirstTest);
    }

    [Fact]
    public async Task Excluded_articles_leave_the_pool_and_are_counted_in_the_409()
    {
        using var caller = await api.CreateCallerAsync();
        await SeedQualifyingArticleAsync(caller);
        // With these two in the draw the pool would hold 15 questions and a session would start.
        await ExcludeAsync(caller, await SeedQualifyingArticleAsync(caller));
        await ExcludeAsync(caller, await SeedQualifyingArticleAsync(caller));

        using var response = await StartSessionAsync(caller);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var counters = await ReadCountersAsync(response);
        Assert.Equal(SessionSize, counters.Required);
        Assert.Equal(5, counters.Available);
        Assert.Equal(5, counters.Missing);
        Assert.Equal(0, counters.AwaitingFirstTest);
        Assert.Equal(2, counters.Excluded);
    }

    [Fact]
    public async Task An_excluded_article_without_a_first_test_counts_as_excluded_not_as_awaiting()
    {
        using var caller = await api.CreateCallerAsync();
        await SeedQualifyingArticleAsync(caller);
        // Ready, never tested, in the draw: finishing its first test grows the pool.
        await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        // Ready, never tested, excluded: its first test would not grow the pool.
        await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5],
            excludedFromDrawAt: DateTimeOffset.UtcNow);

        using var response = await StartSessionAsync(caller);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var counters = await ReadCountersAsync(response);
        Assert.Equal(5, counters.Available);
        Assert.Equal(1, counters.AwaitingFirstTest);
        Assert.Equal(1, counters.Excluded);
    }

    [Fact]
    public async Task A_new_session_holds_no_question_of_an_excluded_article()
    {
        using var caller = await api.CreateCallerAsync();
        var included = new[]
        {
            await SeedQualifyingArticleAsync(caller),
            await SeedQualifyingArticleAsync(caller),
            await SeedQualifyingArticleAsync(caller),
        };
        var excluded = await SeedQualifyingArticleAsync(caller);
        await ExcludeAsync(caller, excluded);

        using var response = await StartSessionAsync(caller);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var ids = (await ReadTestAsync(response)).Questions.Select(q => q.QuestionId).ToList();
        Assert.Equal(SessionSize, ids.Count);
        var excludedQuestions = await PoolAsync(caller, excluded);
        Assert.DoesNotContain(ids, excludedQuestions.Contains);
        var pool = await PoolAsync(caller, included);
        Assert.All(ids, id => Assert.Contains(id, pool));
    }

    [Fact]
    public async Task An_open_session_with_questions_of_an_article_excluded_after_its_start_can_be_finished()
    {
        using var caller = await api.CreateCallerAsync();
        var excludedLater = await SeedQualifyingArticleAsync(caller);
        await SeedQualifyingArticleAsync(caller);
        using var first = await StartSessionAsync(caller);
        var created = await ReadTestAsync(first);
        // The pool is exactly the threshold, so the session holds every question of the article.
        var excludedQuestions = await PoolAsync(caller, excludedLater);
        Assert.All(excludedQuestions, id => Assert.Contains(created.Questions, q => q.QuestionId == id));

        await ExcludeAsync(caller, excludedLater);
        using var second = await StartSessionAsync(caller);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var resumed = await ReadTestAsync(second);
        Assert.Equal(created.Id, resumed.Id);
        Assert.Equal(created.Questions.Select(q => q.QuestionId), resumed.Questions.Select(q => q.QuestionId));

        var last = await AnswerAllAsync(caller, resumed, correct: 6);

        Assert.True(last.Completed);
        Assert.Equal(6, last.CorrectCount);
        Assert.Equal(4, last.IncorrectCount);
        await using var db = api.CreateContext(caller.AccountId);
        Assert.Equal(SessionSize, await db.Answers.CountAsync(a => a.TestSessionId == resumed.Id));
    }

    [Fact]
    public async Task Start_with_exactly_the_threshold_creates_a_session_of_all_pool_questions()
    {
        using var caller = await api.CreateCallerAsync();
        var first = await SeedQualifyingArticleAsync(caller);
        var second = await SeedQualifyingArticleAsync(caller);

        using var response = await StartSessionAsync(caller);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = await ReadJsonAsync(response);
        var root = json.RootElement;
        var id = root.GetProperty("id").GetGuid();
        Assert.Equal($"/api/tests/{id}", response.Headers.Location?.OriginalString);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("articleId").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("articleTitle").ValueKind);
        Assert.False(root.GetProperty("isPostAdd").GetBoolean());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("completedAt").ValueKind);

        var questions = root.GetProperty("questions").EnumerateArray().ToList();
        Assert.Equal(Enumerable.Range(1, SessionSize), questions.Select(q => q.GetProperty("position").GetInt32()));
        Assert.All(questions, q =>
        {
            Assert.False(q.TryGetProperty("correctOptionIndex", out _));
            Assert.Equal(JsonValueKind.Null, q.GetProperty("answer").ValueKind);
        });
        var pool = await PoolAsync(caller, first, second);
        Assert.Equal(pool.Order(), questions.Select(q => q.GetProperty("questionId").GetGuid()).Order());

        await using var db = api.CreateContext(caller.AccountId);
        var session = await db.TestSessions.SingleAsync(s => s.ArticleId == null);
        Assert.Equal(id, session.Id);
        Assert.False(session.IsPostAdd);
        Assert.Equal(SessionSize, await db.TestSessionQuestions.CountAsync(q => q.TestSessionId == id));
    }

    [Fact]
    public async Task Question_positions_follow_the_selector_order()
    {
        // A host whose selector orders the pool by descending id: deterministic, and unlike any order the database
        // or a stray OrderBy in the endpoint would produce, so a re-sort shows up as a mismatch (S-06 relies on it).
        await using var app = api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISessionQuestionSelector>();
            services.AddScoped<ISessionQuestionSelector, DescendingIdSelector>();
        }));
        // Registered and logged in through this host, so the bearer token is issued by the host that checks it.
        var email = ApiFactory.NewEmail();
        using var anonymous = app.CreateClient();
        using (var register = await anonymous.PostAsJsonAsync("/api/auth/register", new { email, password = ApiFactory.Password }))
        {
            register.EnsureSuccessStatusCode();
        }
        using var login = await anonymous.PostAsJsonAsync("/api/auth/login", new { email, password = ApiFactory.Password });
        login.EnsureSuccessStatusCode();
        var tokens = await login.Content.ReadFromJsonAsync<AccessTokenResponse>()
            ?? throw new InvalidOperationException("Login returned no token response.");
        Guid accountId;
        await using (var db = api.CreateContext())
        {
            accountId = await db.Users.Where(a => a.Email == email).Select(a => a.Id).SingleAsync();
        }
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        using var caller = new Caller(client, accountId);
        var articles = new[]
        {
            await SeedQualifyingArticleAsync(caller),
            await SeedQualifyingArticleAsync(caller),
            await SeedQualifyingArticleAsync(caller),
        };

        using var response = await StartSessionAsync(caller);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var session = await ReadTestAsync(response);
        var pool = await PoolAsync(caller, articles);
        var expected = pool.OrderByDescending(id => id).Take(SessionSize).ToList();
        Assert.Equal(expected, session.Questions.OrderBy(q => q.Position).Select(q => q.QuestionId).ToList());
    }

    [Fact]
    public async Task Session_takes_every_weak_question_and_ignores_post_add_errors()
    {
        // The real WeightedSessionQuestionSelector (this host does not replace it). 15 questions: 7 weak (wrong outside
        // the post-add test) and 8 wrong only in the post-add test but right afterwards, i.e. mastered. With 7 weak
        // places the session holds all 7 weak and exactly 3 of the 8, whatever the draw. Were the post-add answers
        // counted, the 8 would sit at 50% errors, be weak too, and the 7 would rarely all make it.
        using var caller = await api.CreateCallerAsync();
        var postAddAt = DateTimeOffset.UtcNow.AddDays(-10);
        var laterAt = DateTimeOffset.UtcNow.AddDays(-5);
        var allWeak = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        await api.SeedAnswersAsync(caller.AccountId, allWeak, isPostAdd: true, postAddAt, Answers(right: [1, 2, 3, 4, 5]));
        await api.SeedAnswersAsync(caller.AccountId, allWeak, isPostAdd: false, laterAt, Answers(wrong: [1, 2, 3, 4, 5]));
        var mixed = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        await api.SeedAnswersAsync(caller.AccountId, mixed, isPostAdd: true, postAddAt, Answers(right: [1, 2], wrong: [3, 4, 5]));
        await api.SeedAnswersAsync(caller.AccountId, mixed, isPostAdd: false, laterAt, Answers(right: [3, 4, 5], wrong: [1, 2]));
        var postAddErrors = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        await api.SeedAnswersAsync(caller.AccountId, postAddErrors, isPostAdd: true, postAddAt, Answers(wrong: [1, 2, 3, 4, 5]));
        await api.SeedAnswersAsync(caller.AccountId, postAddErrors, isPostAdd: false, laterAt, Answers(right: [1, 2, 3, 4, 5]));

        List<Guid> weak;
        List<Guid> mastered;
        await using (var db = api.CreateContext(caller.AccountId))
        {
            var questions = await db.Questions
                .Where(q => q.ArticleId == allWeak || q.ArticleId == mixed || q.ArticleId == postAddErrors)
                .Select(q => new { q.Id, q.ArticleId, q.Position })
                .ToListAsync();
            Assert.Equal(15, questions.Count);
            weak = questions
                .Where(q => q.ArticleId == allWeak || (q.ArticleId == mixed && q.Position <= 2))
                .Select(q => q.Id)
                .ToList();
            mastered = questions.Select(q => q.Id).Except(weak).ToList();
        }
        Assert.Equal(7, weak.Count);
        Assert.Equal(8, mastered.Count);

        using var response = await StartSessionAsync(caller);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var ids = (await ReadTestAsync(response)).Questions.Select(q => q.QuestionId).ToList();
        Assert.Equal(SessionSize, ids.Distinct().Count());
        Assert.All(weak, id => Assert.Contains(id, ids));
        Assert.Equal(3, ids.Count(mastered.Contains));
    }

    [Fact]
    public async Task Start_with_a_larger_pool_picks_distinct_questions_from_the_pool()
    {
        using var caller = await api.CreateCallerAsync();
        var articles = new[]
        {
            await SeedQualifyingArticleAsync(caller),
            await SeedQualifyingArticleAsync(caller),
            await SeedQualifyingArticleAsync(caller),
        };

        using var response = await StartSessionAsync(caller);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var session = await ReadTestAsync(response);
        var ids = session.Questions.Select(q => q.QuestionId).ToList();
        Assert.Equal(SessionSize, ids.Count);
        Assert.Equal(SessionSize, ids.Distinct().Count());
        var pool = await PoolAsync(caller, articles);
        Assert.Equal(15, pool.Count);
        Assert.All(ids, id => Assert.Contains(id, pool));
    }

    [Fact]
    public async Task Second_start_resumes_the_open_session()
    {
        using var caller = await api.CreateCallerAsync();
        await SeedQualifyingArticleAsync(caller);
        await SeedQualifyingArticleAsync(caller);
        using var first = await StartSessionAsync(caller);
        var created = await ReadTestAsync(first);
        using (var answer = await AnswerAsync(caller, created.Id, created.Questions[0].QuestionId, 0))
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }

        using var second = await StartSessionAsync(caller);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var resumed = await ReadTestAsync(second);
        Assert.Equal(created.Id, resumed.Id);
        Assert.Equal(created.Questions.Select(q => q.QuestionId), resumed.Questions.Select(q => q.QuestionId));
        Assert.NotNull(resumed.Questions[0].Answer);
        await using var db = api.CreateContext(caller.AccountId);
        Assert.Equal(1, await db.TestSessions.CountAsync(s => s.ArticleId == null));
    }

    [Fact]
    public async Task Start_after_completion_creates_a_new_session()
    {
        using var caller = await api.CreateCallerAsync();
        await SeedQualifyingArticleAsync(caller);
        await SeedQualifyingArticleAsync(caller);
        using var first = await StartSessionAsync(caller);
        var completed = await ReadTestAsync(first);
        await AnswerAllAsync(caller, completed, correct: SessionSize);

        using var second = await StartSessionAsync(caller);

        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var next = await ReadTestAsync(second);
        Assert.NotEqual(completed.Id, next.Id);
        Assert.False(next.IsPostAdd);
        await using var db = api.CreateContext(caller.AccountId);
        Assert.Equal(2, await db.TestSessions.CountAsync(s => s.ArticleId == null));
    }

    [Fact]
    public async Task Open_session_is_resumed_even_when_the_pool_is_below_the_threshold()
    {
        using var caller = await api.CreateCallerAsync();
        var shrinking = await SeedQualifyingArticleAsync(caller);
        await SeedQualifyingArticleAsync(caller);
        using var first = await StartSessionAsync(caller);
        var created = await ReadTestAsync(first);

        // The article leaves the pool (here by failing; exclusion is covered below); the session's questions stay frozen.
        await using (var db = api.CreateContext(caller.AccountId))
        {
            var article = await db.Articles.SingleAsync(a => a.Id == shrinking);
            article.GenerationStatus = GenerationStatus.Failed;
            await db.SaveChangesAsync();
        }

        using var second = await StartSessionAsync(caller);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var resumed = await ReadTestAsync(second);
        Assert.Equal(created.Id, resumed.Id);
        Assert.Equal(SessionSize, resumed.Questions.Count);
    }

    [Fact]
    public async Task Answers_in_a_session_are_not_post_add_and_complete_it()
    {
        using var caller = await api.CreateCallerAsync();
        await SeedQualifyingArticleAsync(caller);
        await SeedQualifyingArticleAsync(caller);
        using var start = await StartSessionAsync(caller);
        var session = await ReadTestAsync(start);

        var last = await AnswerAllAsync(caller, session, correct: 7);

        Assert.True(last.Completed);
        Assert.Equal(7, last.CorrectCount);
        Assert.Equal(3, last.IncorrectCount);

        await using var db = api.CreateContext(caller.AccountId);
        var answers = await db.Answers.Where(a => a.TestSessionId == session.Id).ToListAsync();
        Assert.Equal(SessionSize, answers.Count);
        Assert.All(answers, a => Assert.False(a.IsPostAdd));
        var saved = await db.TestSessions.SingleAsync(s => s.Id == session.Id);
        Assert.NotNull(saved.CompletedAt);
        Assert.False(saved.IsPostAdd);
    }

    [Fact]
    public async Task Concurrent_starts_return_one_session()
    {
        using var caller = await api.CreateCallerAsync();
        await SeedQualifyingArticleAsync(caller);
        await SeedQualifyingArticleAsync(caller);

        var responses = await Task.WhenAll(StartSessionAsync(caller), StartSessionAsync(caller));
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
            var session = Assert.Single(await db.TestSessions.Where(s => s.ArticleId == null).ToListAsync());
            Assert.Equal(ids[0], session.Id);
            Assert.Equal(SessionSize, await db.TestSessionQuestions.CountAsync(q => q.TestSessionId == session.Id));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task Open_session_endpoint_returns_204_then_the_id()
    {
        using var caller = await api.CreateCallerAsync();
        await SeedQualifyingArticleAsync(caller);
        await SeedQualifyingArticleAsync(caller);

        using (var none = await caller.Client.GetAsync("/api/sessions/open"))
        {
            Assert.Equal(HttpStatusCode.NoContent, none.StatusCode);
        }

        using var start = await StartSessionAsync(caller);
        var session = await ReadTestAsync(start);

        using (var open = await caller.Client.GetAsync("/api/sessions/open"))
        {
            Assert.Equal(HttpStatusCode.OK, open.StatusCode);
            using var json = await ReadJsonAsync(open);
            Assert.Equal(session.Id, json.RootElement.GetProperty("id").GetGuid());
        }

        await AnswerAllAsync(caller, session, correct: SessionSize);

        using (var afterCompletion = await caller.Client.GetAsync("/api/sessions/open"))
        {
            Assert.Equal(HttpStatusCode.NoContent, afterCompletion.StatusCode);
        }
    }

    [Fact]
    public async Task Another_accounts_questions_never_enter_the_pool_and_its_session_is_invisible()
    {
        using var owner = await api.CreateCallerAsync();
        using var other = await api.CreateCallerAsync();
        await SeedQualifyingArticleAsync(owner);
        await SeedQualifyingArticleAsync(owner);
        await SeedQualifyingArticleAsync(other);
        using var start = await StartSessionAsync(owner);
        var session = await ReadTestAsync(start);

        // With the owner's 10 questions counted, the other account would have 15 and a session.
        using var foreignStart = await StartSessionAsync(other);
        using var foreignRead = await other.Client.GetAsync($"/api/tests/{session.Id}");
        using var foreignAnswer = await AnswerAsync(other, session.Id, session.Questions[0].QuestionId, 0);
        using var foreignOpen = await other.Client.GetAsync("/api/sessions/open");

        Assert.Equal(HttpStatusCode.Conflict, foreignStart.StatusCode);
        var counters = await ReadCountersAsync(foreignStart);
        Assert.Equal(5, counters.Available);
        Assert.Equal(HttpStatusCode.NotFound, foreignRead.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignAnswer.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, foreignOpen.StatusCode);

        await using var asOwner = api.CreateContext(owner.AccountId);
        Assert.False(await asOwner.Answers.AnyAsync(a => a.TestSessionId == session.Id));
        await using var asOther = api.CreateContext(other.AccountId);
        Assert.False(await asOther.TestSessions.AnyAsync(s => s.ArticleId == null));
    }

    [Fact]
    public async Task An_open_session_does_not_affect_article_tests()
    {
        using var caller = await api.CreateCallerAsync();
        var article = await SeedQualifyingArticleAsync(caller);
        await SeedQualifyingArticleAsync(caller);
        using var start = await StartSessionAsync(caller);
        Assert.Equal(HttpStatusCode.Created, start.StatusCode);

        using (var details = await caller.Client.GetAsync($"/api/articles/{article}"))
        {
            Assert.Equal(HttpStatusCode.OK, details.StatusCode);
            using var json = await ReadJsonAsync(details);
            Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("openTestId").ValueKind);
        }

        using var articleTest = await caller.Client.PostAsync($"/api/articles/{article}/tests", content: null);

        Assert.Equal(HttpStatusCode.Created, articleTest.StatusCode);
        var test = await ReadTestAsync(articleTest);
        Assert.Equal(article, test.ArticleId);
        Assert.False(test.IsPostAdd);
    }

    // Test-only selector: the first `count` ids of the pool in descending order.
    private sealed class DescendingIdSelector : ISessionQuestionSelector
    {
        public IReadOnlyList<Guid> Select(IReadOnlyList<SessionCandidate> candidates, int count) =>
            candidates.Select(c => c.QuestionId).OrderByDescending(id => id).Take(count).ToList();
    }

    private sealed record AnswerDto(int SelectedOptionIndex, bool IsCorrect, int CorrectOptionIndex);

    private sealed record QuestionDto(Guid QuestionId, int Position, string Text, List<string> Options, AnswerDto? Answer);

    private sealed record TestDto(
        Guid Id, Guid? ArticleId, string? ArticleTitle, bool IsPostAdd, DateTimeOffset? CompletedAt,
        int CorrectCount, int IncorrectCount, List<QuestionDto> Questions);

    private sealed record ResultDto(bool IsCorrect, int CorrectOptionIndex, bool Completed, int CorrectCount, int IncorrectCount);

    private sealed record Counters(int Required, int Available, int Missing, int AwaitingFirstTest, int Excluded);

    // A Ready article with 5 questions and a completed post-add test: the article is in the pool.
    private async Task<Guid> SeedQualifyingArticleAsync(Caller caller)
    {
        var article = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        var at = DateTimeOffset.UtcNow;
        await api.SeedTestSessionAsync(caller.AccountId, article, isPostAdd: true, at, completedAt: at, correct: 5, incorrect: 0);
        return article;
    }

    // Excludes the article from the draw as its owner, through a tracked entity and SaveChanges (lessons.md);
    // the pool rule is checked here on seeded state, the PUT …/exclusion endpoint in ArticleEndpointsTests.
    private async Task ExcludeAsync(Caller caller, Guid articleId)
    {
        await using var db = api.CreateContext(caller.AccountId);
        var article = await db.Articles.SingleAsync(a => a.Id == articleId);
        article.ExcludedFromDrawAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
    }

    // Per-position results for SeedAnswersAsync.
    private static Dictionary<int, bool> Answers(int[]? right = null, int[]? wrong = null) =>
        (right ?? []).Select(p => (Position: p, Correct: true))
            .Concat((wrong ?? []).Select(p => (Position: p, Correct: false)))
            .ToDictionary(x => x.Position, x => x.Correct);

    private async Task<List<Guid>> PoolAsync(Caller caller, params Guid[] articles)
    {
        await using var db = api.CreateContext(caller.AccountId);
        return await db.Questions.Where(q => articles.Contains(q.ArticleId)).Select(q => q.Id).ToListAsync();
    }

    private static Task<HttpResponseMessage> StartSessionAsync(Caller caller) =>
        caller.Client.PostAsync("/api/sessions", content: null);

    private static Task<HttpResponseMessage> AnswerAsync(Caller caller, Guid testId, Guid questionId, int selectedOptionIndex) =>
        caller.Client.PostAsJsonAsync($"/api/tests/{testId}/answers", new { questionId, selectedOptionIndex });

    // Answers every question in session order: the first `correct` with the right option, the rest wrongly.
    // The key is read from the database, because a session position says nothing about the article position.
    private async Task<ResultDto> AnswerAllAsync(Caller caller, TestDto session, int correct)
    {
        Dictionary<Guid, int> key;
        await using (var db = api.CreateContext(caller.AccountId))
        {
            var ids = session.Questions.Select(q => q.QuestionId).ToList();
            key = await db.Questions.Where(q => ids.Contains(q.Id)).ToDictionaryAsync(q => q.Id, q => q.CorrectOptionIndex);
        }

        ResultDto? last = null;
        for (var i = 0; i < session.Questions.Count; i++)
        {
            var question = session.Questions[i];
            var right = key[question.QuestionId];
            using var response = await AnswerAsync(caller, session.Id, question.QuestionId, i < correct ? right : (right + 1) % 4);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            last = await response.Content.ReadFromJsonAsync<ResultDto>();
        }

        return last ?? throw new InvalidOperationException("The session had no questions to answer.");
    }

    private static async Task<Counters> ReadCountersAsync(HttpResponseMessage response)
    {
        using var json = await ReadJsonAsync(response);
        var root = json.RootElement;
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("detail").GetString()));
        return new Counters(
            root.GetProperty("requiredQuestions").GetInt32(),
            root.GetProperty("availableQuestions").GetInt32(),
            root.GetProperty("missingQuestions").GetInt32(),
            root.GetProperty("articlesAwaitingFirstTest").GetInt32(),
            root.GetProperty("excludedArticles").GetInt32());
    }

    private static async Task<TestDto> ReadTestAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<TestDto>()
        ?? throw new InvalidOperationException("The response carried no test.");

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonDocument>()
        ?? throw new InvalidOperationException("The response carried no body.");
}
