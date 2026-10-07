using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using rewise.Data;
using rewise.Settings;

namespace rewise.Generation;

// Processes one queued generation job (FR-007). The worker calls it in a loop today; in F-01 a Container Apps Job
// entry point calls the same method. Only the pick-up query crosses accounts; everything after it runs in a scope
// whose CurrentAccount is the article's owner, so reads and writes go through the FR-003 barrier. That includes the
// owner's model key (AccountApiKeys): the model is only ever called with the key of the article's own account.
public sealed class GenerationProcessor(
    IServiceScopeFactory scopes,
    IQuestionGenerator generator,
    TimeProvider time,
    IOptions<GenerationOptions> options,
    ILogger<GenerationProcessor> logger)
{
    // Returns whether a job was found (processed or not); false means the queue is empty.
    public async Task<bool> ProcessNextAsync(CancellationToken ct)
    {
        var settings = options.Value;
        var now = time.GetUtcNow();
        var staleBefore = now.AddMinutes(-settings.LeaseMinutes);
        var retryAfter = now.AddSeconds(-settings.RetryDelaySeconds);

        // 1. Pick the next job, in a scope without an account.
        Guid articleId;
        Guid accountId;
        using (var pickScope = scopes.CreateScope())
        {
            var pickDb = pickScope.ServiceProvider.GetRequiredService<RewiseDbContext>();
            var job = await pickDb.Articles
                // barrier-exception: worker picks the next job across accounts; reads only (Id, AccountId), all further work runs scoped to that account
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(a => (a.GenerationStatus == GenerationStatus.Queued &&
                             (a.GenerationAttempts == 0 || a.UpdatedAt <= retryAfter)) ||
                            (a.GenerationStatus == GenerationStatus.Generating && a.GenerationStartedAt < staleBefore))
                .OrderBy(a => a.UpdatedAt)
                .ThenBy(a => a.Id)
                .Select(a => new { a.Id, a.AccountId })
                .FirstOrDefaultAsync(ct);
            if (job is null)
            {
                return false;
            }
            (articleId, accountId) = (job.Id, job.AccountId);
        }

        // 2. From here on, the article's owner is the current account.
        using var scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<CurrentAccount>().Id = accountId;
        var db = scope.ServiceProvider.GetRequiredService<RewiseDbContext>();

        // Loaded through the barrier: questions are only ever written under an article read as its owner.
        var article = await db.Articles.SingleOrDefaultAsync(a => a.Id == articleId, ct);
        if (article is null || !IsClaimable(article, staleBefore, retryAfter))
        {
            // Changed between the two queries (e.g. a manual retry); the next call sees the current state.
            return true;
        }

        // A stale Generating article that already used every attempt (the process died mid-call each time):
        // fail it without another paid call, so a crash loop never becomes an unbounded retry loop.
        if (article.GenerationAttempts >= settings.MaxAttempts)
        {
            await RecordFailureAsync(db, article, QuestionGenerationErrorCategory.Transient,
                "attempts exhausted by abandoned runs", settings);
            return true;
        }

        // The owner's key, read in the owner's scope (no second barrier exception). Checked before the claim: without
        // a key the article fails at once, with no attempt used and no model call; its content is left as it is.
        string? apiKey = null;
        if (generator.RequiresApiKey)
        {
            var keys = scope.ServiceProvider.GetRequiredService<AccountApiKeys>();
            var missingReason = "the account has no usable API key";
            try
            {
                apiKey = await keys.GetPlaintextAsync(ct);
            }
            catch (CryptographicException)
            {
                // The ciphertext cannot be decrypted (e.g. the key ring was lost): for the owner it is the same as no
                // key, and only a new key in Settings helps. Its own reason in the log, so the operator can tell the
                // two apart; the exception's message is not recorded.
                apiKey = null;
                missingReason = "the account's stored API key cannot be decrypted";
            }

            if (string.IsNullOrWhiteSpace(apiKey))
            {
                await RecordFailureAsync(db, article, QuestionGenerationErrorCategory.ApiKeyMissing, missingReason, settings);
                return true;
            }
        }

        article.GenerationStatus = GenerationStatus.Generating;
        article.GenerationStartedAt = now;
        article.GenerationAttempts++;
        article.UpdatedAt = now;
        if (!await TrySaveAsync(db, article, ct))
        {
            return true;
        }

        // 3. Generate and validate; the article's content is only read, never changed.
        IReadOnlyList<GeneratedQuestion> questions;
        try
        {
            var generated = await generator.GenerateAsync(apiKey, article.Title, article.Content, ct);
            questions = QuestionSetValidator.Validate(generated, settings.MinQuestions, settings.MaxQuestions, Random.Shared);
        }
        catch (QuestionGenerationException ex)
        {
            // The message is written to be logged (statuses, codes, limits); an inner exception's is not.
            await RecordFailureAsync(db, article, ex.Category, ex.Message, settings);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // An unexpected generator failure is a bug: logged as an Error, then it takes the bounded retry path
            // instead of a lease-long wait. Types and stack frames only, never a message (ours or an inner one's):
            // it could quote a model response or the article. Hence no `ex` passed to the logger either.
            LogUnexpectedException(article, ex);
            await RecordFailureAsync(db, article, QuestionGenerationErrorCategory.Transient,
                $"unexpected {ex.GetType().Name}", settings);
            return true;
        }

        var completedAt = time.GetUtcNow();
        var position = 1;
        foreach (var question in questions)
        {
            article.Questions.Add(new Question
            {
                Position = position++,
                Text = question.Text,
                Options = question.Options.ToList(),
                CorrectOptionIndex = question.CorrectOptionIndex,
                CreatedAt = completedAt,
            });
        }
        article.GenerationStatus = GenerationStatus.Ready;
        article.GenerationError = null;
        article.UpdatedAt = completedAt;

        // One SaveChanges: the questions and Ready land together, stamped with the owner's account.
        // Not the caller's token: a paid answer is kept even while the host is stopping.
        if (!await TrySaveAsync(db, article, CancellationToken.None))
        {
            return true;
        }
        logger.LogInformation(GenerationLogEvents.GenerationReady,
            "Article {ArticleId} ready with {Count} questions (attempt {Attempt})", article.Id, questions.Count, article.GenerationAttempts);
        return true;
    }

    // The article's row version (xmin) moved since it was loaded: another worker claimed or finished it, or the
    // owner retried it. That writer's state stands; this job is dropped without overwriting it.
    private const string QuestionPositionIndex = "ix_questions_article_id_position";

    private async Task<bool> TrySaveAsync(RewiseDbContext db, Article article, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        // EF inserts the new questions before it updates the article, so a set another worker already saved
        // surfaces as the (article_id, position) unique index rather than the row version.
        catch (Exception ex) when (ex is DbUpdateConcurrencyException ||
                                   ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: QuestionPositionIndex })
        {
            logger.LogWarning(GenerationLogEvents.GenerationJobDropped,
                "Article {ArticleId} was changed by another writer; this generation job is dropped", article.Id);
            return false;
        }
    }

    // A re-queued article (attempts > 0) waits RetryDelaySeconds, so a rate limit or a brief outage is not
    // retried within milliseconds; a manual retry resets attempts and is picked up at once.
    private static bool IsClaimable(Article article, DateTimeOffset staleBefore, DateTimeOffset retryAfter) =>
        (article.GenerationStatus == GenerationStatus.Queued &&
         (article.GenerationAttempts == 0 || article.UpdatedAt <= retryAfter)) ||
        (article.GenerationStatus == GenerationStatus.Generating && article.GenerationStartedAt < staleBefore);

    // 4. Transient/InvalidOutput with attempts left: back to Queued (one automatic retry by default).
    // Otherwise, and always for every other category (Permanent, ApiKeyMissing, ApiKeyRejected, any new one): Failed
    // with the category, so a key problem never turns into paid retries. No questions are written on failure.
    // `reason` is logged as is, so it must never carry the article, a model response or a key.
    private async Task RecordFailureAsync(
        RewiseDbContext db, Article article, QuestionGenerationErrorCategory category, string reason, GenerationOptions settings)
    {
        var retry = IsRetryable(category) && article.GenerationAttempts < settings.MaxAttempts;

        article.GenerationStatus = retry ? GenerationStatus.Queued : GenerationStatus.Failed;
        // Only a final failure carries a category; a re-queued article reads as plain Queued (the log keeps the cause).
        article.GenerationError = retry ? null : category.ToString();
        if (retry)
        {
            article.GenerationStartedAt = null;
        }
        article.UpdatedAt = time.GetUtcNow();

        // Not the caller's token: the outcome is recorded even while the host is stopping.
        if (!await TrySaveAsync(db, article, CancellationToken.None))
        {
            return;
        }
        // Logged once per failure: a re-queue is a Warning, the final Failed an Error.
        if (retry)
        {
            logger.LogWarning(GenerationLogEvents.GenerationRequeued, FailureTemplate,
                article.Id, category, article.GenerationAttempts, article.GenerationStatus, reason);
        }
        else
        {
            logger.LogError(GenerationLogEvents.GenerationFailed, FailureTemplate,
                article.Id, category, article.GenerationAttempts, article.GenerationStatus, reason);
        }
    }

    // An explicit list: a category added later is final unless it is named here.
    private static bool IsRetryable(QuestionGenerationErrorCategory category) =>
        category is QuestionGenerationErrorCategory.Transient or QuestionGenerationErrorCategory.InvalidOutput;

    private const string FailureTemplate = "Article {ArticleId} generation failed ({Category}, attempt {Attempt}), now {Status}: {Reason}";

    private const string UnexpectedExceptionTemplate =
        "Question generator threw for article {ArticleId} (attempt {Attempt}): {ExceptionTypes}";

    // One line of text; the stack frames go only into the structured state (StackTrace), so a plain console
    // formatter does not split the event into many records.
    private void LogUnexpectedException(Article article, Exception ex)
    {
        var types = DescribeTypes(ex);
        List<KeyValuePair<string, object?>> state =
        [
            new("ArticleId", article.Id),
            new("Attempt", article.GenerationAttempts),
            new("ExceptionTypes", types),
            new("StackTrace", DescribeStack(ex)),
            new("{OriginalFormat}", UnexpectedExceptionTemplate),
        ];
        logger.Log(LogLevel.Error, GenerationLogEvents.GeneratorUnexpectedException, state, null,
            (_, _) => $"Question generator threw for article {article.Id} (attempt {article.GenerationAttempts}): {types}");
    }

    // The InnerException chain by type, outermost first: "System.InvalidOperationException <- System.FormatException".
    private static string DescribeTypes(Exception ex) =>
        string.Join(" <- ", Chain(ex).Select(link => link.GetType().FullName ?? link.GetType().Name));

    // The stack frames of each link in the chain; StackTrace holds frames only, unlike ToString(), which adds Message.
    private static string DescribeStack(Exception ex) =>
        string.Join(Environment.NewLine, Chain(ex).Select(link =>
            $"--- {link.GetType().FullName ?? link.GetType().Name}{Environment.NewLine}{link.StackTrace}"));

    private static IEnumerable<Exception> Chain(Exception ex)
    {
        for (Exception? link = ex; link is not null; link = link.InnerException)
        {
            yield return link;
        }
    }
}
