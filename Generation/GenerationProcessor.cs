using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using rewise.Data;

namespace rewise.Generation;

// Processes one queued generation job (FR-007). The worker calls it in a loop today; in F-01 a Container Apps Job
// entry point calls the same method. Only the pick-up query crosses accounts; everything after it runs in a scope
// whose CurrentAccount is the article's owner, so reads and writes go through the FR-003 barrier.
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
                .Where(a => a.GenerationStatus == GenerationStatus.Queued ||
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
        if (article is null || !IsClaimable(article, staleBefore))
        {
            // Changed between the two queries (e.g. a manual retry); the next call sees the current state.
            return true;
        }

        // A stale Generating article that already used every attempt (the process died mid-call each time):
        // fail it without another paid call, so a crash loop never becomes an unbounded retry loop.
        if (article.GenerationAttempts >= settings.MaxAttempts)
        {
            await RecordFailureAsync(db, article, QuestionGenerationErrorCategory.Transient, settings);
            return true;
        }

        article.GenerationStatus = GenerationStatus.Generating;
        article.GenerationStartedAt = now;
        article.GenerationAttempts++;
        article.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        // 3. Generate and validate; the article's content is only read, never changed.
        IReadOnlyList<GeneratedQuestion> questions;
        try
        {
            var generated = await generator.GenerateAsync(article.Title, article.Content, ct);
            questions = QuestionSetValidator.Validate(generated, settings.MinQuestions, settings.MaxQuestions, Random.Shared);
        }
        catch (QuestionGenerationException ex)
        {
            await RecordFailureAsync(db, article, ex.Category, settings);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // An unexpected generator failure takes the bounded retry path instead of a lease-long wait.
            // Type only: an exception message could quote a model response.
            logger.LogWarning("Question generator threw {ExceptionType}; treated as Transient", ex.GetType().Name);
            await RecordFailureAsync(db, article, QuestionGenerationErrorCategory.Transient, settings);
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
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Article {ArticleId} ready with {Count} questions (attempt {Attempt})",
            article.Id, questions.Count, article.GenerationAttempts);
        return true;
    }

    private static bool IsClaimable(Article article, DateTimeOffset staleBefore) =>
        article.GenerationStatus == GenerationStatus.Queued ||
        (article.GenerationStatus == GenerationStatus.Generating && article.GenerationStartedAt < staleBefore);

    // 4. Transient/InvalidOutput with attempts left: back to Queued (one automatic retry by default).
    // Otherwise, and always for Permanent: Failed with the category. No questions are written on failure.
    private async Task RecordFailureAsync(
        RewiseDbContext db, Article article, QuestionGenerationErrorCategory category, GenerationOptions settings)
    {
        var retry = category != QuestionGenerationErrorCategory.Permanent && article.GenerationAttempts < settings.MaxAttempts;

        article.GenerationStatus = retry ? GenerationStatus.Queued : GenerationStatus.Failed;
        article.GenerationError = category.ToString();
        if (retry)
        {
            article.GenerationStartedAt = null;
        }
        article.UpdatedAt = time.GetUtcNow();

        // Not the caller's token: the outcome is recorded even while the host is stopping.
        await db.SaveChangesAsync(CancellationToken.None);
        logger.LogWarning("Article {ArticleId} generation failed ({Category}, attempt {Attempt}); now {Status}",
            article.Id, category, article.GenerationAttempts, article.GenerationStatus);
    }
}
