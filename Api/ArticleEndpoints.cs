using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using rewise.Articles;
using rewise.Data;
using rewise.Generation;
using rewise.Settings;

namespace rewise.Api;

// Nullable on purpose: a missing field reaches the handler and becomes a 400, not a JSON binding failure.
public sealed record CreateArticleRequest(string? Title, string? Content);

public sealed record ArticleCreatedResponse(Guid Id);

// The desired state, not a toggle: repeating a request changes nothing. Nullable, so a missing field becomes a 400.
public sealed record SetExclusionRequest(bool? Excluded);

// A test of the article that has ended (CompletedAt is set), with its score; IsPostAdd marks the post-add test (FR-008).
public sealed record CompletedTestSummary(
    Guid Id, DateTimeOffset CompletedAt, bool IsPostAdd, int CorrectCount, int IncorrectCount);

// Excluded: the article is out of the cross-library draw (FR-006); always false before Ready.
// OpenTestId is the article's one unfinished test, if any; LastCompletedTest is the latest completed test of any kind.
public sealed record ArticleSummaryResponse(
    Guid Id,
    string Title,
    string Status,
    DateTimeOffset CreatedAt,
    int QuestionCount,
    bool Excluded,
    Guid? OpenTestId,
    CompletedTestSummary? LastCompletedTest);

// The article's post-add test (FR-008): CompletedAt is null while it is still in progress.
public sealed record PostAddTestSummary(Guid Id, DateTimeOffset? CompletedAt, int CorrectCount, int IncorrectCount);

// Excluded as on the list; LastTest is the latest completed test that is not post-add (the post-add one is
// PostAddTest); CompletedTestCount counts the post-add test too.
// No questions: the answer key leaves the server only through an answered test question (TestSessionEndpoints).
public sealed record ArticleDetailsResponse(
    Guid Id,
    string Title,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? GenerationStartedAt,
    string? Error,
    int QuestionCount,
    bool Excluded,
    PostAddTestSummary? PostAddTest,
    Guid? OpenTestId,
    CompletedTestSummary? LastTest,
    int CompletedTestCount);

// Adding a pasted article (FR-004), its generation progress and question count (FR-007), a manual retry, and
// excluding a Ready article from the cross-library draw or including it again (FR-006).
// Every query goes through the filtered DbSets, so a foreign article id reads as "not found" (FR-003).
// Nothing here calls the model: an added or retried article waits as Queued for the generation worker.
public static class ArticleEndpoints
{
    // The project's only advisory-lock namespace (first key of pg_advisory_xact_lock); the second key is the account.
    private const int GenerationLimitLockClass = 1;

    // The ProblemDetails extension that tells this 409 apart from retry's other 409s (not Failed, a concurrent change).
    public const string ApiKeyRequiredCode = "api-key-required";

    public static RouteGroupBuilder MapArticleEndpoints(this RouteGroupBuilder api)
    {
        var articles = api.MapGroup("/articles");

        articles.MapPost("", CreateAsync);
        articles.MapGet("", ListAsync);
        articles.MapGet("/{id:guid}", GetAsync);
        articles.MapPost("/{id:guid}/retry", RetryAsync);
        articles.MapPut("/{id:guid}/exclusion", SetExclusionAsync);

        return api;
    }

    private static async Task<Results<Created<ArticleCreatedResponse>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        CreateArticleRequest request,
        RewiseDbContext db,
        IOptions<ArticleOptions> options,
        IQuestionGenerator generator,
        AccountApiKeys apiKeys,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var limits = options.Value;
        var errors = new Dictionary<string, string[]>();

        var content = request.Content?.Trim() ?? string.Empty;
        if (content.Length < limits.MinContentLength || content.Length > limits.MaxContentLength)
        {
            errors["content"] =
                [$"Content must be between {limits.MinContentLength} and {limits.MaxContentLength} characters (got {content.Length})."];
        }

        var title = request.Title?.Trim();
        if (title is { Length: > 0 } && title.Length > limits.MaxTitleLength)
        {
            errors["title"] = [$"Title must be at most {limits.MaxTitleLength} characters."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        // Before the limit and before anything is written: an article that cannot be generated is not saved and
        // costs no request. A key removed after this check is caught by the processor (ApiKeyMissing).
        if (await ApiKeyRequiredAsync(generator, apiKeys, cancellationToken))
        {
            return ApiKeyRequired();
        }

        await using var transaction = await BeginLimitTransactionAsync(db, cancellationToken);
        var now = time.GetUtcNow();
        if (await CountRecentRequestsAsync(db, now, cancellationToken) >= limits.DailyGenerationLimit)
        {
            // Checked before anything is written: over the limit the text is not saved at all.
            return DailyLimitReached(limits.DailyGenerationLimit);
        }

        var article = new Article
        {
            Title = string.IsNullOrEmpty(title) ? DefaultTitle(content, limits.MaxTitleLength) : title,
            Content = content,
            GenerationStatus = GenerationStatus.Queued,
            GenerationAttempts = 0,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Articles.Add(article);
        db.GenerationRequests.Add(new GenerationRequest
        {
            ArticleId = article.Id,
            Kind = GenerationRequestKind.Add,
            RequestedAt = now,
        });

        // One SaveChanges: the article and its request are saved together; SaveChanges stamps both with the account.
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return TypedResults.Created($"/api/articles/{article.Id}", new ArticleCreatedResponse(article.Id));
    }

    private static async Task<Ok<List<ArticleSummaryResponse>>> ListAsync(
        RewiseDbContext db, CancellationToken cancellationToken)
    {
        // No content and no questions: the list only needs enough to find an article again and pick a test.
        // Test fields are history and are read whatever the status; questions count only once the article is Ready.
        var rows = await db.Articles
            .AsNoTracking()
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Select(a => new
            {
                a.Id,
                a.Title,
                a.GenerationStatus,
                a.CreatedAt,
                QuestionCount = a.GenerationStatus == GenerationStatus.Ready
                    ? db.Questions.Count(q => q.ArticleId == a.Id)
                    : 0,
                Excluded = a.ExcludedFromDrawAt != null,
                OpenTestId = db.TestSessions
                    .Where(s => s.ArticleId == a.Id && s.CompletedAt == null)
                    .Select(s => (Guid?)s.Id)
                    .FirstOrDefault(),
                // Inline rather than CompletedTests(...): a method call inside the projection cannot be translated.
                LastCompletedTest = db.TestSessions
                    .Where(s => s.ArticleId == a.Id && s.CompletedAt != null)
                    .OrderByDescending(s => s.CompletedAt)
                    .ThenByDescending(s => s.Id)
                    .Select(s => new CompletedTestSummary(
                        s.Id,
                        s.CompletedAt ?? default, // never null: completed tests only
                        s.IsPostAdd,
                        db.Answers.Count(x => x.TestSessionId == s.Id && x.IsCorrect),
                        db.Answers.Count(x => x.TestSessionId == s.Id && !x.IsCorrect)))
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(rows
            .Select(a => new ArticleSummaryResponse(
                a.Id,
                a.Title,
                a.GenerationStatus.ToString(),
                a.CreatedAt,
                a.QuestionCount,
                a.Excluded,
                a.OpenTestId,
                a.LastCompletedTest))
            .ToList());
    }

    private static async Task<Results<Ok<ArticleDetailsResponse>, NotFound>> GetAsync(
        Guid id, RewiseDbContext db, CancellationToken cancellationToken)
    {
        var article = await db.Articles
            .AsNoTracking()
            .Where(a => a.Id == id)
            .Select(a => new
            {
                a.Id,
                a.Title,
                a.GenerationStatus,
                a.CreatedAt,
                a.GenerationStartedAt,
                a.GenerationError,
                Excluded = a.ExcludedFromDrawAt != null,
            })
            .SingleOrDefaultAsync(cancellationToken);

        // Another account's article is filtered out, so it is indistinguishable from one that does not exist.
        if (article is null)
        {
            return TypedResults.NotFound();
        }

        // Questions of an article that is not Ready (e.g. left from an earlier attempt) are never counted.
        var questionCount = article.GenerationStatus == GenerationStatus.Ready
            ? await db.Questions.CountAsync(q => q.ArticleId == article.Id, cancellationToken)
            : 0;

        var postAddTest = await db.TestSessions
            .AsNoTracking()
            .Where(s => s.ArticleId == article.Id && s.IsPostAdd)
            .Select(s => new PostAddTestSummary(
                s.Id,
                s.CompletedAt,
                db.Answers.Count(a => a.TestSessionId == s.Id && a.IsCorrect),
                db.Answers.Count(a => a.TestSessionId == s.Id && !a.IsCorrect)))
            .SingleOrDefaultAsync(cancellationToken);

        // At most one unfinished test per article (ix_test_sessions_article_id_open), post-add or not.
        var openTestId = await db.TestSessions
            .AsNoTracking()
            .Where(s => s.ArticleId == article.Id && s.CompletedAt == null)
            .Select(s => (Guid?)s.Id)
            .SingleOrDefaultAsync(cancellationToken);

        var lastTest = await CompletedTests(db, article.Id)
            .Where(s => !s.IsPostAdd)
            .Select(s => new CompletedTestSummary(
                s.Id,
                s.CompletedAt ?? default, // never null: completed tests only
                s.IsPostAdd,
                db.Answers.Count(a => a.TestSessionId == s.Id && a.IsCorrect),
                db.Answers.Count(a => a.TestSessionId == s.Id && !a.IsCorrect)))
            .FirstOrDefaultAsync(cancellationToken);

        var completedTestCount = await CompletedTests(db, article.Id).CountAsync(cancellationToken);

        return TypedResults.Ok(new ArticleDetailsResponse(
            article.Id,
            article.Title,
            article.GenerationStatus.ToString(),
            article.CreatedAt,
            article.GenerationStartedAt,
            article.GenerationError,
            questionCount,
            article.Excluded,
            postAddTest,
            openTestId,
            lastTest,
            completedTestCount));
    }

    private static async Task<Results<Accepted, NotFound, ProblemHttpResult>> RetryAsync(
        Guid id,
        RewiseDbContext db,
        IOptions<ArticleOptions> options,
        IQuestionGenerator generator,
        AccountApiKeys apiKeys,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        // Loaded through the filtered set before anything is written: the article_id FK only checks that the
        // article exists, not whose it is, so a raw id must never become a GenerationRequest.
        var article = await db.Articles.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (article is null)
        {
            return TypedResults.NotFound();
        }

        if (article.GenerationStatus != GenerationStatus.Failed)
        {
            return TypedResults.Problem(
                detail: $"Only a failed generation can be retried; the article is {article.GenerationStatus}.",
                statusCode: StatusCodes.Status409Conflict);
        }

        // After 404 and the state check, before the limit: without a key the retry would only fail again.
        if (await ApiKeyRequiredAsync(generator, apiKeys, cancellationToken))
        {
            return ApiKeyRequired();
        }

        var limits = options.Value;
        await using var transaction = await BeginLimitTransactionAsync(db, cancellationToken);
        var now = time.GetUtcNow();
        if (await CountRecentRequestsAsync(db, now, cancellationToken) >= limits.DailyGenerationLimit)
        {
            return DailyLimitReached(limits.DailyGenerationLimit);
        }

        // A new request starts from scratch; the content is never touched.
        article.GenerationStatus = GenerationStatus.Queued;
        article.GenerationAttempts = 0;
        article.GenerationError = null;
        article.GenerationStartedAt = null;
        article.UpdatedAt = now;
        db.GenerationRequests.Add(new GenerationRequest
        {
            ArticleId = article.Id,
            Kind = GenerationRequestKind.Retry,
            RequestedAt = now,
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // The article changed since it was read (a concurrent retry, or the worker): nothing is saved.
            return TypedResults.Problem(
                detail: "The article changed while retrying; reload it and try again.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return TypedResults.Accepted($"/api/articles/{article.Id}");
    }

    private static async Task<Results<NoContent, ValidationProblem, NotFound, ProblemHttpResult>> SetExclusionAsync(
        Guid id,
        SetExclusionRequest request,
        RewiseDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (request.Excluded is not { } excluded)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["excluded"] = ["The excluded field is required."],
            });
        }

        // Tracked and loaded through the filtered set: a foreign id reads as "not found", and the write goes
        // through the SaveChanges barrier (no ExecuteUpdate, lessons.md).
        var article = await db.Articles.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (article is null)
        {
            return TypedResults.NotFound();
        }

        // Ready only: before that the generation worker still writes the article, and a lost xmin race
        // would make it drop its job.
        if (article.GenerationStatus != GenerationStatus.Ready)
        {
            return TypedResults.Problem(
                detail: $"Only an article with ready questions can be excluded or included; the article is {article.GenerationStatus}.",
                statusCode: StatusCodes.Status409Conflict);
        }

        // Already in the desired state: nothing is written, so the date of the first exclusion stays.
        if ((article.ExcludedFromDrawAt != null) == excluded)
        {
            return TypedResults.NoContent();
        }

        // Nothing is deleted either way: the questions and their answer history stay, and come back on inclusion.
        var now = time.GetUtcNow();
        article.ExcludedFromDrawAt = excluded ? now : null;
        article.UpdatedAt = now;

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A concurrent exclusion request changed the article since it was read: nothing is saved.
            return TypedResults.Problem(
                detail: "The article changed while updating; reload it and try again.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return TypedResults.NoContent();
    }

    // The article's completed tests, latest first; a tie on CompletedAt goes to the larger id, as on the list.
    private static IQueryable<TestSession> CompletedTests(RewiseDbContext db, Guid articleId) =>
        db.TestSessions
            .AsNoTracking()
            .Where(s => s.ArticleId == articleId && s.CompletedAt != null)
            .OrderByDescending(s => s.CompletedAt)
            .ThenByDescending(s => s.Id);

    // The daily limit is a count followed by an insert: without a lock, parallel requests of one account all pass the
    // count before any of them commits. The lock is held until commit or rollback (dispose), so the next request of
    // the account waits and counts the committed row; other accounts take another key and never wait.
    private static async Task<IDbContextTransaction> BeginLimitTransactionAsync(
        RewiseDbContext db, CancellationToken cancellationToken)
    {
        var accountId = db.CurrentAccountId
            ?? throw new InvalidOperationException("The daily generation limit needs a current account.");
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // barrier-exception: per-account advisory lock for the daily generation limit; reads or writes no owned rows
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock({GenerationLimitLockClass}, hashtext({accountId.ToString()}))",
                cancellationToken);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    // The caller's requests (adds and retries) in the last 24 hours; the query filter scopes the count to the account.
    // Callers hold the lock from BeginLimitTransactionAsync, or parallel requests overshoot the limit.
    private static Task<int> CountRecentRequestsAsync(RewiseDbContext db, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var since = now.AddHours(-24);
        return db.GenerationRequests.CountAsync(r => r.RequestedAt > since, cancellationToken);
    }

    // Whether generation needs the caller's own key and the caller has none. Status only: the key is never decrypted here.
    private static async Task<bool> ApiKeyRequiredAsync(
        IQuestionGenerator generator, AccountApiKeys apiKeys, CancellationToken cancellationToken) =>
        generator.RequiresApiKey && !(await apiKeys.GetStatusAsync(cancellationToken)).Configured;

    // The client recognises this 409 only by the `code` extension, never by the status alone.
    private static ProblemHttpResult ApiKeyRequired() =>
        TypedResults.Problem(
            title: "API key required",
            detail: "Add your OpenAI API key in Settings to generate questions.",
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = ApiKeyRequiredCode,
            });

    private static ProblemHttpResult DailyLimitReached(int limit) =>
        TypedResults.Problem(
            title: "Daily generation limit reached",
            detail: $"An account can request question generation at most {limit} times in 24 hours. Try again later.",
            statusCode: StatusCodes.Status429TooManyRequests);

    // The first non-empty line of the content, cut to the title limit without splitting a surrogate pair.
    private static string DefaultTitle(string content, int maxLength)
    {
        var line = content
            .Split('\n')
            .Select(l => l.Trim())
            .First(l => l.Length > 0);

        if (line.Length <= maxLength)
        {
            return line;
        }

        var length = char.IsHighSurrogate(line[maxLength - 1]) ? maxLength - 1 : maxLength;
        return line[..length].TrimEnd();
    }
}
