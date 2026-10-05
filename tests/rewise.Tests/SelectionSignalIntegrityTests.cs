using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using rewise.Data;
using rewise.Sessions;
using Xunit;

namespace rewise.Tests;

// Risk #2: the post-add flag is decided by the server and answers from a post-add test never feed question selection
// (FR-008, FR-011, CLAUDE.md). Every answer here goes through the real endpoints, so the server writes each flag;
// nothing is seeded with a flag the test chose. The expected values come from the rule ("the first test of an article
// is post-add, later tests and sessions never; a post-add answer is not a signal"), not from the selector's weights
// or its weak/mastered split: the selection input is recorded at the ISessionQuestionSelector boundary and compared
// with "never answered" and with the answers the test itself sent.
public sealed class SelectionSignalIntegrityTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    // Sessions:QuestionCount is the default 10; two articles of 5 questions fill the pool exactly.
    private const int SessionSize = 10;

    [Fact]
    public async Task Article_tests_ignore_a_post_add_flag_in_the_request()
    {
        using var caller = await api.CreateCallerAsync();
        var article = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);

        // The first test asks not to be post-add, and its answers say the same: the rule makes it post-add anyway.
        using var first = await StartTestAsync(caller, article, requestedFlag: false, HttpStatusCode.Created);
        Assert.True(first.RootElement.GetProperty("isPostAdd").GetBoolean());
        var firstId = first.RootElement.GetProperty("id").GetGuid();
        await AnswerAllAsync(caller, firstId, QuestionIds(first), requestedFlag: false, correct: _ => true);

        // The second test asks to be post-add, and so do its answers: only the first test of an article is.
        using var second = await StartTestAsync(caller, article, requestedFlag: true, HttpStatusCode.Created);
        Assert.False(second.RootElement.GetProperty("isPostAdd").GetBoolean());
        var secondId = second.RootElement.GetProperty("id").GetGuid();
        await AnswerAllAsync(caller, secondId, QuestionIds(second), requestedFlag: true, correct: _ => true);

        await using var db = api.CreateContext(caller.AccountId);
        Assert.True((await db.TestSessions.SingleAsync(s => s.Id == firstId)).IsPostAdd);
        Assert.False((await db.TestSessions.SingleAsync(s => s.Id == secondId)).IsPostAdd);
        Assert.Equal(new[] { true, true, true }, await AnswerFlagsAsync(db, firstId));
        Assert.Equal(new[] { false, false, false }, await AnswerFlagsAsync(db, secondId));
    }

    [Fact]
    public async Task A_session_ignores_a_post_add_flag_in_the_request()
    {
        using var caller = await api.CreateCallerAsync();
        // Pool membership only (a completed post-add test per article); this test is about the session's own flag.
        await SeedQualifyingArticleAsync(caller);
        await SeedQualifyingArticleAsync(caller);

        // A request flag would trip ck_test_sessions_session_not_post_add as a 500 if it reached the row.
        using var start = await caller.Client.PostAsJsonAsync("/api/sessions", Flags(true));
        Assert.Equal(HttpStatusCode.Created, start.StatusCode);
        using var session = await ReadJsonAsync(start);
        Assert.False(session.RootElement.GetProperty("isPostAdd").GetBoolean());
        var sessionId = session.RootElement.GetProperty("id").GetGuid();
        await AnswerAllAsync(caller, sessionId, QuestionIds(session), requestedFlag: true, correct: _ => true);

        await using var db = api.CreateContext(caller.AccountId);
        Assert.False((await db.TestSessions.SingleAsync(s => s.Id == sessionId)).IsPostAdd);
        Assert.Equal(Enumerable.Repeat(false, SessionSize), await AnswerFlagsAsync(db, sessionId));
    }

    [Fact]
    public async Task Post_add_answers_leave_the_selection_input_as_never_answered_and_later_answers_count()
    {
        var recorder = new RecordingSelector();
        await using var app = api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISessionQuestionSelector>();
            services.AddSingleton<ISessionQuestionSelector>(recorder);
        }));
        using var caller = await api.CreateCallerAsync(app);
        var x = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        var y = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);

        // Step 1: the post-add tests through the endpoints, X answered all wrong, Y all right.
        using var postAddX = await StartTestAsync(caller, x, requestedFlag: null, HttpStatusCode.Created);
        using var postAddY = await StartTestAsync(caller, y, requestedFlag: null, HttpStatusCode.Created);
        Assert.True(postAddX.RootElement.GetProperty("isPostAdd").GetBoolean());
        Assert.True(postAddY.RootElement.GetProperty("isPostAdd").GetBoolean());
        await AnswerAllAsync(caller, postAddX.RootElement.GetProperty("id").GetGuid(), QuestionIds(postAddX), null, _ => false);
        await AnswerAllAsync(caller, postAddY.RootElement.GetProperty("id").GetGuid(), QuestionIds(postAddY), null, _ => true);

        using (var start = await caller.Client.PostAsync("/api/sessions", content: null))
        {
            Assert.Equal(HttpStatusCode.Created, start.StatusCode);
        }

        // Whether a post-add answer was right or wrong, the question reaches selection exactly as one never asked.
        var firstInput = Assert.Single(recorder.Calls);
        Assert.Equal(SessionSize, firstInput.Count);
        Assert.All(firstInput, c => Assert.Equal(new SessionCandidate(c.QuestionId, 0, 0, null, false), c));

        // Step 2: counted answers. The open session (in the recorder's order), every second question wrong ...
        var expected = firstInput.ToDictionary(c => c.QuestionId, _ => new Expected());
        Guid sessionId;
        IReadOnlyList<Guid> sessionQuestions;
        using (var open = await caller.Client.PostAsync("/api/sessions", content: null))
        {
            Assert.Equal(HttpStatusCode.OK, open.StatusCode);
            using var session = await ReadJsonAsync(open);
            sessionId = session.RootElement.GetProperty("id").GetGuid();
            sessionQuestions = QuestionIds(session);
        }
        await AnswerAllAsync(caller, sessionId, sessionQuestions, null, i => i % 2 == 0);
        for (var i = 0; i < sessionQuestions.Count; i++)
        {
            expected[sessionQuestions[i]].Record(correct: i % 2 == 0);
        }

        // ... then X's second test, all right: it is not post-add, so it counts and becomes each X question's latest.
        using var laterX = await StartTestAsync(caller, x, requestedFlag: null, HttpStatusCode.Created);
        Assert.False(laterX.RootElement.GetProperty("isPostAdd").GetBoolean());
        var laterXQuestions = QuestionIds(laterX);
        await AnswerAllAsync(caller, laterX.RootElement.GetProperty("id").GetGuid(), laterXQuestions, null, _ => true);
        foreach (var id in laterXQuestions)
        {
            expected[id].Record(correct: true);
        }

        using (var next = await caller.Client.PostAsync("/api/sessions", content: null))
        {
            Assert.Equal(HttpStatusCode.Created, next.StatusCode);
        }

        // Exactly the answers this test sent outside the post-add tests; the post-add answers of step 1 are not there.
        Assert.Equal(2, recorder.Calls.Count);
        var secondInput = recorder.Calls[1];
        Assert.Equal(expected.Keys.Order(), secondInput.Select(c => c.QuestionId).Order());
        Assert.All(secondInput, c =>
        {
            var e = expected[c.QuestionId];
            Assert.Equal(e.Counted, c.CountedAnswers);
            Assert.Equal(e.Incorrect, c.CountedIncorrect);
            Assert.Equal(e.LastIncorrect, c.LastAnswerIncorrect);
            Assert.NotNull(c.LastAnsweredAt);
        });
    }

    // Records each selection input; returns the first `count` candidates by id, so the session order is stable.
    // A singleton per derived host, and each test builds its own host, so no two tests share it.
    private sealed class RecordingSelector : ISessionQuestionSelector
    {
        private readonly List<IReadOnlyList<SessionCandidate>> _calls = [];

        public IReadOnlyList<IReadOnlyList<SessionCandidate>> Calls
        {
            get
            {
                lock (_calls)
                {
                    return _calls.ToList();
                }
            }
        }

        public IReadOnlyList<Guid> Select(IReadOnlyList<SessionCandidate> candidates, int count)
        {
            lock (_calls)
            {
                _calls.Add(candidates.ToList());
            }

            return candidates.Select(c => c.QuestionId).Order().Take(count).ToList();
        }
    }

    // The counted history the rule expects for one question, from the answers this test sent.
    private sealed class Expected
    {
        public int Counted { get; private set; }

        public int Incorrect { get; private set; }

        public bool LastIncorrect { get; private set; }

        public void Record(bool correct)
        {
            Counted++;
            Incorrect += correct ? 0 : 1;
            LastIncorrect = !correct;
        }
    }

    // A Ready article with 5 questions and a completed post-add test: the article is in the session pool.
    private async Task SeedQualifyingArticleAsync(Caller caller)
    {
        var article = await api.SeedArticleAsync(caller.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        var at = DateTimeOffset.UtcNow;
        await api.SeedTestSessionAsync(caller.AccountId, article, isPostAdd: true, at, completedAt: at, correct: 5, incorrect: 0);
    }

    // Both spellings a client might try; the endpoints bind neither.
    private static Dictionary<string, object> Flags(bool value) =>
        new() { ["isPostAdd"] = value, ["is_post_add"] = value };

    // Starts the article's test, with a post-add flag in the body when `requestedFlag` is set.
    private static async Task<JsonDocument> StartTestAsync(
        Caller caller, Guid articleId, bool? requestedFlag, HttpStatusCode expectedStatus)
    {
        var path = $"/api/articles/{articleId}/tests";
        using var response = requestedFlag is { } flag
            ? await caller.Client.PostAsJsonAsync(path, Flags(flag))
            : await caller.Client.PostAsync(path, content: null);
        Assert.Equal(expectedStatus, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    // Answers the questions in the given order, the i-th right when `correct(i)`; the key is read from the database.
    private async Task AnswerAllAsync(
        Caller caller, Guid testId, IReadOnlyList<Guid> questionIds, bool? requestedFlag, Func<int, bool> correct)
    {
        Dictionary<Guid, int> key;
        await using (var db = api.CreateContext(caller.AccountId))
        {
            key = await db.Questions.Where(q => questionIds.Contains(q.Id)).ToDictionaryAsync(q => q.Id, q => q.CorrectOptionIndex);
        }

        for (var i = 0; i < questionIds.Count; i++)
        {
            var right = key[questionIds[i]];
            var body = new Dictionary<string, object>
            {
                ["questionId"] = questionIds[i],
                ["selectedOptionIndex"] = correct(i) ? right : (right + 1) % 4,
            };
            if (requestedFlag is { } flag)
            {
                foreach (var (name, value) in Flags(flag))
                {
                    body[name] = value;
                }
            }

            using var response = await caller.Client.PostAsJsonAsync($"/api/tests/{testId}/answers", body);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    private static List<Guid> QuestionIds(JsonDocument test) =>
        test.RootElement.GetProperty("questions").EnumerateArray()
            .OrderBy(q => q.GetProperty("position").GetInt32())
            .Select(q => q.GetProperty("questionId").GetGuid())
            .ToList();

    private static Task<List<bool>> AnswerFlagsAsync(RewiseDbContext db, Guid testId) =>
        db.Answers.Where(a => a.TestSessionId == testId).Select(a => a.IsPostAdd).ToListAsync();

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonDocument>()
        ?? throw new InvalidOperationException("The response carried no body.");
}
