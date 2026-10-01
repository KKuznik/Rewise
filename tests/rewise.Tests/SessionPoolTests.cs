using Microsoft.EntityFrameworkCore;
using rewise.Data;
using rewise.Sessions;
using Xunit;

namespace rewise.Tests;

// Pins the pool + history query behind the cross-library session (FR-011): only counted answers (is_post_add = false)
// feed a candidate, the pool predicate is the S-05 one plus the S-07 exclusion (FR-006), and another account's history
// never shows up (FR-003).
// A dropped post-add filter does not throw, it silently skews the signal, so each part of it has a named test.
public sealed class SessionPoolTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    // Whole seconds, so the timestamptz round trip is exact.
    private static readonly DateTimeOffset T0 = new(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_wrong_answer_only_in_the_post_add_test_is_not_counted()
    {
        var account = await CreateAccountAsync();
        var article = await api.SeedArticleAsync(account, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        await api.SeedAnswersAsync(account, article, isPostAdd: true, T0, AllWrong(1, 2, 3, 4, 5));

        var candidates = await LoadAsync(account);

        Assert.Equal(5, candidates.Count);
        Assert.All(candidates, c =>
        {
            Assert.Equal(0, c.CountedAnswers);
            Assert.Equal(0, c.CountedIncorrect);
            Assert.Null(c.LastAnsweredAt);
            Assert.False(c.LastAnswerIncorrect);
        });
    }

    [Fact]
    public async Task Answers_from_later_article_tests_and_sessions_are_counted_with_the_latest_one()
    {
        var account = await CreateAccountAsync();
        var article = await api.SeedArticleAsync(account, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        var questions = await QuestionIdsByPositionAsync(account, article);
        await api.SeedAnswersAsync(account, article, isPostAdd: true, T0, AllWrong(1, 2));
        // A later article test: question 1 wrong, question 2 right.
        await api.SeedAnswersAsync(account, article, isPostAdd: false, T0.AddDays(1),
            new Dictionary<int, bool> { [1] = false, [2] = true });
        // A session after that: question 1 right, question 2 wrong.
        await api.SeedSessionAnswersAsync(account, T0.AddDays(2),
            new Dictionary<Guid, bool> { [questions[1]] = true, [questions[2]] = false });

        var candidates = (await LoadAsync(account)).ToDictionary(c => c.QuestionId);

        var first = candidates[questions[1]];
        Assert.Equal(2, first.CountedAnswers);
        Assert.Equal(1, first.CountedIncorrect);
        Assert.Equal(T0.AddDays(2), first.LastAnsweredAt);
        Assert.False(first.LastAnswerIncorrect);

        var second = candidates[questions[2]];
        Assert.Equal(2, second.CountedAnswers);
        Assert.Equal(1, second.CountedIncorrect);
        Assert.Equal(T0.AddDays(2), second.LastAnsweredAt);
        Assert.True(second.LastAnswerIncorrect);

        var untouched = candidates[questions[3]];
        Assert.Equal(0, untouched.CountedAnswers);
        Assert.Null(untouched.LastAnsweredAt);
    }

    [Fact]
    public async Task A_post_add_answer_never_becomes_the_latest_counted_answer()
    {
        var account = await CreateAccountAsync();
        var article = await api.SeedArticleAsync(account, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        // Out of the real order on purpose: the post-add answer is the newest one and wrong.
        await api.SeedAnswersAsync(account, article, isPostAdd: false, T0, new Dictionary<int, bool> { [1] = true });
        await api.SeedAnswersAsync(account, article, isPostAdd: true, T0.AddDays(5), AllWrong(1));

        var candidate = Assert.Single(await LoadAsync(account), c => c.CountedAnswers > 0);

        Assert.Equal(1, candidate.CountedAnswers);
        Assert.Equal(0, candidate.CountedIncorrect);
        Assert.Equal(T0, candidate.LastAnsweredAt);
        Assert.False(candidate.LastAnswerIncorrect);
    }

    [Fact]
    public async Task On_an_equal_answered_at_the_wrong_answer_is_the_latest()
    {
        var account = await CreateAccountAsync();
        var article = await api.SeedArticleAsync(account, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        await api.SeedAnswersAsync(account, article, isPostAdd: true, T0, new Dictionary<int, bool>());
        // Both orders of insertion, so the result does not depend on which row the database happens to return first.
        await api.SeedAnswersAsync(account, article, isPostAdd: false, T0.AddDays(1),
            new Dictionary<int, bool> { [1] = true, [2] = false });
        await api.SeedAnswersAsync(account, article, isPostAdd: false, T0.AddDays(1),
            new Dictionary<int, bool> { [1] = false, [2] = true });

        var tied = (await LoadAsync(account)).Where(c => c.CountedAnswers > 0).ToList();

        Assert.Equal(2, tied.Count);
        Assert.All(tied, c =>
        {
            Assert.Equal(2, c.CountedAnswers);
            Assert.Equal(1, c.CountedIncorrect);
            Assert.Equal(T0.AddDays(1), c.LastAnsweredAt);
            Assert.True(c.LastAnswerIncorrect);
        });
    }

    [Fact]
    public async Task The_pool_holds_only_questions_of_Ready_articles_with_a_completed_post_add_test()
    {
        var account = await CreateAccountAsync();
        var qualifying = await api.SeedArticleAsync(account, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        await api.SeedAnswersAsync(account, qualifying, isPostAdd: true, T0, new Dictionary<int, bool>());
        // Ready, never tested.
        await api.SeedArticleAsync(account, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        // Ready, post-add test started but not finished.
        var interrupted = await api.SeedArticleAsync(account, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        await api.SeedTestSessionAsync(account, interrupted, isPostAdd: true, T0, completedAt: null, correct: 1, incorrect: 0);
        // Not Ready, even with a completed post-add test.
        var failed = await api.SeedArticleAsync(account, GenerationStatus.Failed, questionPositions: [1, 2, 3, 4, 5]);
        await api.SeedAnswersAsync(account, failed, isPostAdd: true, T0, new Dictionary<int, bool>());

        var candidates = await LoadAsync(account);

        var expected = (await QuestionIdsByPositionAsync(account, qualifying)).Values.Order();
        Assert.Equal(expected, candidates.Select(c => c.QuestionId).Order());
    }

    [Fact]
    public async Task Questions_of_an_excluded_article_are_not_candidates()
    {
        var account = await CreateAccountAsync();
        var included = await api.SeedArticleAsync(account, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        await api.SeedAnswersAsync(account, included, isPostAdd: true, T0, new Dictionary<int, bool>());
        // Ready with a completed post-add test, so only the exclusion keeps it out.
        var excluded = await api.SeedArticleAsync(
            account, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5], excludedFromDrawAt: T0.AddDays(1));
        await api.SeedAnswersAsync(account, excluded, isPostAdd: true, T0, new Dictionary<int, bool>());

        var candidates = await LoadAsync(account);

        var expected = (await QuestionIdsByPositionAsync(account, included)).Values.Order();
        Assert.Equal(expected, candidates.Select(c => c.QuestionId).Order());
    }

    [Fact]
    public async Task Including_an_excluded_article_brings_its_questions_back_with_the_same_history()
    {
        var account = await CreateAccountAsync();
        var article = await api.SeedArticleAsync(account, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        var questions = await QuestionIdsByPositionAsync(account, article);
        await api.SeedAnswersAsync(account, article, isPostAdd: true, T0, AllWrong(1, 2, 3, 4, 5));
        await api.SeedAnswersAsync(account, article, isPostAdd: false, T0.AddDays(1),
            new Dictionary<int, bool> { [1] = false, [2] = true });
        await api.SeedAnswersAsync(account, article, isPostAdd: false, T0.AddDays(2),
            new Dictionary<int, bool> { [1] = true, [2] = false });
        var before = (await LoadAsync(account)).OrderBy(c => c.QuestionId).ToList();

        await SetExcludedFromDrawAtAsync(account, article, T0.AddDays(3));
        Assert.Empty(await LoadAsync(account));

        await SetExcludedFromDrawAtAsync(account, article, null);
        var after = (await LoadAsync(account)).OrderBy(c => c.QuestionId).ToList();

        Assert.Equal(before, after);
        var first = after.Single(c => c.QuestionId == questions[1]);
        Assert.Equal(2, first.CountedAnswers);
        Assert.Equal(1, first.CountedIncorrect);
        Assert.Equal(T0.AddDays(2), first.LastAnsweredAt);
        Assert.False(first.LastAnswerIncorrect);
        var second = after.Single(c => c.QuestionId == questions[2]);
        Assert.Equal(2, second.CountedAnswers);
        Assert.Equal(1, second.CountedIncorrect);
        Assert.Equal(T0.AddDays(2), second.LastAnsweredAt);
        Assert.True(second.LastAnswerIncorrect);
    }

    [Fact]
    public async Task Another_accounts_history_does_not_change_the_candidates()
    {
        var owner = await CreateAccountAsync();
        var other = await CreateAccountAsync();
        var ownArticle = await api.SeedArticleAsync(owner, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        await api.SeedAnswersAsync(owner, ownArticle, isPostAdd: true, T0, new Dictionary<int, bool>());
        await api.SeedAnswersAsync(owner, ownArticle, isPostAdd: false, T0.AddDays(1),
            new Dictionary<int, bool> { [1] = false, [2] = true });
        var before = await LoadAsync(owner);

        var foreignArticle = await api.SeedArticleAsync(other, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        await api.SeedAnswersAsync(other, foreignArticle, isPostAdd: true, T0, new Dictionary<int, bool>());
        await api.SeedAnswersAsync(other, foreignArticle, isPostAdd: false, T0.AddDays(3), AllWrong(1, 2, 3, 4, 5));
        var after = await LoadAsync(owner);

        Assert.Equal(before.OrderBy(c => c.QuestionId), after.OrderBy(c => c.QuestionId));
        var own = (await QuestionIdsByPositionAsync(owner, ownArticle)).Values.Order();
        Assert.Equal(own, after.Select(c => c.QuestionId).Order());
        Assert.Equal(5, (await LoadAsync(other)).Count);
    }

    private static Dictionary<int, bool> AllWrong(params int[] positions) =>
        positions.ToDictionary(p => p, _ => false);

    private async Task<List<SessionCandidate>> LoadAsync(Guid accountId)
    {
        await using var db = api.CreateContext(accountId);
        return await SessionPool.LoadAsync(db, CancellationToken.None);
    }

    // As the owner, through a tracked entity and SaveChanges, so the write barrier applies (lessons.md).
    private async Task SetExcludedFromDrawAtAsync(Guid accountId, Guid articleId, DateTimeOffset? excludedFromDrawAt)
    {
        await using var db = api.CreateContext(accountId);
        var article = await db.Articles.SingleAsync(a => a.Id == articleId);
        article.ExcludedFromDrawAt = excludedFromDrawAt;
        await db.SaveChangesAsync();
    }

    private async Task<Dictionary<int, Guid>> QuestionIdsByPositionAsync(Guid accountId, Guid articleId)
    {
        await using var db = api.CreateContext(accountId);
        return await db.Questions.Where(q => q.ArticleId == articleId).ToDictionaryAsync(q => q.Position, q => q.Id);
    }

    private async Task<Guid> CreateAccountAsync()
    {
        await using var db = api.CreateContext();
        var email = ApiFactory.NewEmail();
        var account = new Account { Id = Guid.NewGuid(), UserName = email, Email = email };
        db.Users.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }
}
