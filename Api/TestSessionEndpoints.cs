using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using rewise.Data;
using rewise.Sessions;

namespace rewise.Api;

// Nullable on purpose: a missing field reaches the handler and becomes a 400, not a JSON binding failure.
public sealed record SubmitAnswerRequest(Guid? QuestionId, int? SelectedOptionIndex);

// Present only for a question that has an answer: the correct option never leaves the server before that.
public sealed record TestAnswerResponse(int SelectedOptionIndex, bool IsCorrect, int CorrectOptionIndex);

// No field with the correct option: it is revealed only through Answer, once the question is answered.
public sealed record TestQuestionResponse(
    Guid QuestionId, int Position, string Text, IReadOnlyList<string> Options, TestAnswerResponse? Answer);

// The state of a test of one article or of a cross-library session (FR-009); both share one shape and one flow.
// ArticleId and ArticleTitle are null for a cross-library session, whose IsPostAdd is always false.
public sealed record TestSessionResponse(
    Guid Id,
    Guid? ArticleId,
    string? ArticleTitle,
    bool IsPostAdd,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt,
    int CorrectCount,
    int IncorrectCount,
    IReadOnlyList<TestQuestionResponse> Questions);

public sealed record AnswerResultResponse(
    bool IsCorrect, int CorrectOptionIndex, bool Completed, int CorrectCount, int IncorrectCount);

// The account's unfinished cross-library session, for the library's "Continue session".
public sealed record OpenSessionResponse(Guid Id);

// A test of one article (FR-008) or a cross-library session (FR-009): start or resume, read its state without the
// answer key, answer one question. A session is a TestSession without an article, so reading and answering it take
// the same /api/tests paths. Every query goes through the filtered DbSets, so a foreign article, test, session or
// question reads as "not found" or never enters the pool (FR-003).
// The post-add decision is made when the test starts and copied into every answer, never taken from a request;
// a session is never post-add, so its answers always feed question selection (FR-011). A session picks its questions
// from the account's answer history without the post-add answers (SessionPool, WeightedSessionQuestionSelector).
public static class TestSessionEndpoints
{
    public static RouteGroupBuilder MapTestSessionEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/articles/{id:guid}/tests", StartAsync);

        api.MapPost("/sessions", StartSessionAsync);
        api.MapGet("/sessions/open", GetOpenSessionAsync);

        var tests = api.MapGroup("/tests");
        tests.MapGet("/{id:guid}", GetAsync);
        tests.MapPost("/{id:guid}/answers", AnswerAsync);

        return api;
    }

    private static async Task<Results<Created<TestSessionResponse>, Ok<TestSessionResponse>, NotFound, ProblemHttpResult>> StartAsync(
        Guid id, RewiseDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var article = await db.Articles
            .AsNoTracking()
            .Where(a => a.Id == id)
            .Select(a => new { a.Id, a.GenerationStatus })
            .SingleOrDefaultAsync(cancellationToken);
        if (article is null)
        {
            return TypedResults.NotFound();
        }

        if (article.GenerationStatus != GenerationStatus.Ready)
        {
            return TypedResults.Problem(
                detail: $"A test can start only once the questions are ready; the article is {article.GenerationStatus}.",
                statusCode: StatusCodes.Status409Conflict);
        }

        // Resuming never creates a test: an interrupted post-add test stays the post-add test.
        if (await FindOpenTestAsync(db, article.Id, cancellationToken) is { } openId)
        {
            return TypedResults.Ok(await LoadExistingStateAsync(db, openId, cancellationToken));
        }

        // FR-008: only the article's very first test is the post-add one.
        var isPostAdd = !await db.TestSessions.AnyAsync(s => s.ArticleId == article.Id, cancellationToken);
        var questionIds = await db.Questions
            .AsNoTracking()
            .Where(q => q.ArticleId == article.Id)
            .OrderBy(q => q.Position)
            .Select(q => q.Id)
            .ToListAsync(cancellationToken);
        if (questionIds.Count == 0)
        {
            // A test without questions could never complete, and as the article's open test it would block every later one.
            return TypedResults.Problem(
                detail: "The article has no questions to test.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var now = time.GetUtcNow();
        var session = new TestSession
        {
            ArticleId = article.Id,
            IsPostAdd = isPostAdd,
            StartedAt = now,
            UpdatedAt = now,
        };
        db.TestSessions.Add(session);
        for (var i = 0; i < questionIds.Count; i++)
        {
            db.TestSessionQuestions.Add(new TestSessionQuestion
            {
                TestSessionId = session.Id,
                QuestionId = questionIds[i],
                Position = i + 1,
            });
        }

        try
        {
            // One SaveChanges: the test and its frozen questions are saved together.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex, "ix_test_sessions_article_id_post_add", "ix_test_sessions_article_id_open"))
        {
            // A concurrent start (another tab) won the partial unique index; its test is the one to continue.
            // Decided by the index, not by the read above, so a second start can never add a test without the flag.
            db.ChangeTracker.Clear();
            if (await FindOpenTestAsync(db, article.Id, cancellationToken) is { } winnerId)
            {
                return TypedResults.Ok(await LoadExistingStateAsync(db, winnerId, cancellationToken));
            }

            return TypedResults.Problem(
                detail: "Another test of this article started at the same time; reload the article and try again.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return TypedResults.Created($"/api/tests/{session.Id}", await LoadExistingStateAsync(db, session.Id, cancellationToken));
    }

    // FR-009: resume the open session, or refuse with the pool counters below the threshold, or start a new one.
    private static async Task<Results<Created<TestSessionResponse>, Ok<TestSessionResponse>, ProblemHttpResult>> StartSessionAsync(
        RewiseDbContext db,
        ISessionQuestionSelector selector,
        IOptions<CrossLibrarySessionOptions> options,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        // Open session first, pool second: its questions are frozen, so it can be finished even if the pool shrank.
        if (await FindOpenSessionAsync(db, cancellationToken) is { } openId)
        {
            return TypedResults.Ok(await LoadExistingStateAsync(db, openId, cancellationToken));
        }

        var required = options.Value.QuestionCount;

        // The pool (Ready articles in the draw with a completed post-add test) with each question's counted history:
        // answers from post-add tests are left out of the signal (FR-008, FR-011). The same query sets the threshold count.
        var pool = await SessionPool.LoadAsync(db, cancellationToken);
        if (pool.Count < required)
        {
            // Ready articles in the draw still waiting for a completed first test: finishing it is how the pool grows.
            // The pool's article predicate without the post-add condition; an excluded article would not grow it.
            var awaitingFirstTest = await db.Articles
                .AsNoTracking()
                .CountAsync(a =>
                    a.GenerationStatus == GenerationStatus.Ready &&
                    a.ExcludedFromDrawAt == null &&
                    !db.TestSessions.Any(s => s.ArticleId == a.Id && s.IsPostAdd && s.CompletedAt != null),
                    cancellationToken);
            // Ready articles excluded from the draw (FR-006), with or without a first test: including them is the
            // other way the pool grows.
            var excludedArticles = await db.Articles
                .AsNoTracking()
                .CountAsync(a => a.GenerationStatus == GenerationStatus.Ready && a.ExcludedFromDrawAt != null, cancellationToken);
            var missing = required - pool.Count;
            return TypedResults.Problem(
                detail: $"A session needs {required} questions; the library has {pool.Count} ({missing} missing).",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?>
                {
                    ["requiredQuestions"] = required,
                    ["availableQuestions"] = pool.Count,
                    ["missingQuestions"] = missing,
                    ["articlesAwaitingFirstTest"] = awaitingFirstTest,
                    ["excludedArticles"] = excludedArticles,
                });
        }

        // FR-011: weak and mastered places, each drawn by weight from the counted history.
        var questionIds = selector.Select(pool, required);

        var now = time.GetUtcNow();
        var session = new TestSession
        {
            ArticleId = null,
            // A constant, never from the request: only an article's first test is post-add (FR-008).
            IsPostAdd = false,
            StartedAt = now,
            UpdatedAt = now,
        };
        db.TestSessions.Add(session);
        // The selector's order is the session order; sorting here would undo its shuffle.
        for (var i = 0; i < questionIds.Count; i++)
        {
            db.TestSessionQuestions.Add(new TestSessionQuestion
            {
                TestSessionId = session.Id,
                QuestionId = questionIds[i],
                Position = i + 1,
            });
        }

        try
        {
            // One SaveChanges: the session and its frozen questions are saved together.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex, "ix_test_sessions_account_id_open_session"))
        {
            // A concurrent start (another tab) won the partial unique index; its session is the one to continue.
            // Decided by the index, not by the read above, so an account never holds two open sessions.
            db.ChangeTracker.Clear();
            if (await FindOpenSessionAsync(db, cancellationToken) is { } winnerId)
            {
                return TypedResults.Ok(await LoadExistingStateAsync(db, winnerId, cancellationToken));
            }

            return TypedResults.Problem(
                detail: "Another session started at the same time; reload the library and try again.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return TypedResults.Created($"/api/tests/{session.Id}", await LoadExistingStateAsync(db, session.Id, cancellationToken));
    }

    private static async Task<Results<Ok<OpenSessionResponse>, NoContent>> GetOpenSessionAsync(
        RewiseDbContext db, CancellationToken cancellationToken) =>
        await FindOpenSessionAsync(db, cancellationToken) is { } id
            ? TypedResults.Ok(new OpenSessionResponse(id))
            : TypedResults.NoContent();

    private static async Task<Results<Ok<TestSessionResponse>, NotFound>> GetAsync(
        Guid id, RewiseDbContext db, CancellationToken cancellationToken)
    {
        // Another account's test is filtered out, so it is indistinguishable from one that does not exist.
        var state = await LoadStateAsync(db, id, cancellationToken);
        return state is null ? TypedResults.NotFound() : TypedResults.Ok(state);
    }

    private static async Task<Results<Ok<AnswerResultResponse>, ValidationProblem, NotFound, ProblemHttpResult>> AnswerAsync(
        Guid id, SubmitAnswerRequest request, RewiseDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.QuestionId is null)
        {
            errors["questionId"] = ["A question id is required."];
        }
        // The upper bound depends on the question's options, checked once the question is loaded.
        if (request.SelectedOptionIndex is not >= 0)
        {
            errors["selectedOptionIndex"] = ["The selected option index must not be negative."];
        }
        if (request.QuestionId is not { } questionId || request.SelectedOptionIndex is not { } selected || errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var session = await db.TestSessions.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (session is null)
        {
            return TypedResults.NotFound();
        }

        if (session.CompletedAt is not null)
        {
            return TypedResults.Problem(
                detail: "The test is already completed.",
                statusCode: StatusCodes.Status409Conflict);
        }

        // Scored against the question frozen into this test, never against anything the request says.
        var scored = await (
                from item in db.TestSessionQuestions
                where item.TestSessionId == session.Id && item.QuestionId == questionId
                join question in db.Questions on item.QuestionId equals question.Id
                select new { question.CorrectOptionIndex, OptionCount = question.Options.Count })
            .SingleOrDefaultAsync(cancellationToken);
        if (scored is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["questionId"] = ["The question is not part of this test."],
            });
        }

        if (selected >= scored.OptionCount)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["selectedOptionIndex"] = [$"The selected option index must be between 0 and {scored.OptionCount - 1}."],
            });
        }

        var correct = scored.CorrectOptionIndex;

        var previous = await db.Answers
            .AsNoTracking()
            .Where(a => a.TestSessionId == session.Id)
            .Select(a => new { a.QuestionId, a.IsCorrect })
            .ToListAsync(cancellationToken);
        if (previous.Any(a => a.QuestionId == questionId))
        {
            return AlreadyAnswered();
        }

        var questionCount = await db.TestSessionQuestions.CountAsync(q => q.TestSessionId == session.Id, cancellationToken);
        var isCorrect = selected == correct;
        var now = time.GetUtcNow();

        db.Answers.Add(new Answer
        {
            TestSessionId = session.Id,
            QuestionId = questionId,
            SelectedOptionIndex = selected,
            IsCorrect = isCorrect,
            // FR-008: copied from the test at write time; post-add answers never feed question selection (FR-011).
            IsPostAdd = session.IsPostAdd,
            AnsweredAt = now,
        });
        // Every answer touches the test row, so two concurrent last answers conflict on its xmin Version.
        session.UpdatedAt = now;
        var completed = previous.Count + 1 >= questionCount;
        if (completed)
        {
            session.CompletedAt = now;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another answer to this test was saved since it was read: nothing is saved, the client reloads the state.
            return TypedResults.Problem(
                detail: "The test changed while answering; reload it and try again.",
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex, "ix_answers_test_session_id_question_id"))
        {
            return AlreadyAnswered();
        }

        var correctCount = previous.Count(a => a.IsCorrect) + (isCorrect ? 1 : 0);
        var incorrectCount = previous.Count + 1 - correctCount;
        return TypedResults.Ok(new AnswerResultResponse(isCorrect, correct, completed, correctCount, incorrectCount));
    }

    private static Task<Guid?> FindOpenTestAsync(RewiseDbContext db, Guid articleId, CancellationToken cancellationToken) =>
        db.TestSessions
            .AsNoTracking()
            .Where(s => s.ArticleId == articleId && s.CompletedAt == null)
            .Select(s => (Guid?)s.Id)
            .SingleOrDefaultAsync(cancellationToken);

    // At most one per account (ix_test_sessions_account_id_open_session); the query filter keeps it the caller's own.
    private static Task<Guid?> FindOpenSessionAsync(RewiseDbContext db, CancellationToken cancellationToken) =>
        db.TestSessions
            .AsNoTracking()
            .Where(s => s.ArticleId == null && s.CompletedAt == null)
            .Select(s => (Guid?)s.Id)
            .SingleOrDefaultAsync(cancellationToken);

    // For a test just read or written by this request; its absence would be a bug, not a 404.
    private static async Task<TestSessionResponse> LoadExistingStateAsync(
        RewiseDbContext db, Guid testId, CancellationToken cancellationToken) =>
        await LoadStateAsync(db, testId, cancellationToken)
        ?? throw new InvalidOperationException($"Test {testId} disappeared while it was being returned.");

    private static async Task<TestSessionResponse?> LoadStateAsync(
        RewiseDbContext db, Guid testId, CancellationToken cancellationToken)
    {
        var session = await db.TestSessions
            .AsNoTracking()
            .Where(s => s.Id == testId)
            .Select(s => new { s.Id, s.ArticleId, s.IsPostAdd, s.StartedAt, s.CompletedAt })
            .SingleOrDefaultAsync(cancellationToken);
        if (session is null)
        {
            return null;
        }

        string? title = null;
        if (session.ArticleId is { } articleId)
        {
            title = await db.Articles
                .AsNoTracking()
                .Where(a => a.Id == articleId)
                .Select(a => a.Title)
                .SingleOrDefaultAsync(cancellationToken);
        }

        var questions = await (
                from item in db.TestSessionQuestions.AsNoTracking()
                where item.TestSessionId == session.Id
                join question in db.Questions.AsNoTracking() on item.QuestionId equals question.Id
                orderby item.Position
                select new { question.Id, item.Position, question.Text, question.Options, question.CorrectOptionIndex })
            .ToListAsync(cancellationToken);

        var answers = await db.Answers
            .AsNoTracking()
            .Where(a => a.TestSessionId == session.Id)
            .Select(a => new { a.QuestionId, a.SelectedOptionIndex, a.IsCorrect })
            .ToDictionaryAsync(a => a.QuestionId, cancellationToken);

        var correctCount = answers.Values.Count(a => a.IsCorrect);
        return new TestSessionResponse(
            session.Id,
            session.ArticleId,
            title,
            session.IsPostAdd,
            session.StartedAt,
            session.CompletedAt,
            correctCount,
            answers.Count - correctCount,
            questions
                .Select(q => new TestQuestionResponse(
                    q.Id,
                    q.Position,
                    q.Text,
                    q.Options,
                    answers.TryGetValue(q.Id, out var answer)
                        ? new TestAnswerResponse(answer.SelectedOptionIndex, answer.IsCorrect, q.CorrectOptionIndex)
                        : null))
                .ToList());
    }

    private static bool IsUniqueViolation(DbUpdateException ex, params string[] constraints) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgres &&
        constraints.Contains(postgres.ConstraintName);

    private static ProblemHttpResult AlreadyAnswered() =>
        TypedResults.Problem(
            detail: "This question of the test already has an answer.",
            statusCode: StatusCodes.Status409Conflict);
}
