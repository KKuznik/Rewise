using Microsoft.EntityFrameworkCore;
using Npgsql;
using rewise.Data;
using Xunit;

namespace rewise.Tests;

// The FR-003 barrier on tests, their frozen questions and answers, plus the guarantees the schema itself enforces.
public sealed class TestSessionIsolationTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Each_account_sees_only_its_own_tests_positions_and_answers()
    {
        var a = await CreateAccountAsync();
        var b = await CreateAccountAsync();
        var ofA = await AddAnsweredTestAsync(a);
        var ofB = await AddAnsweredTestAsync(b);

        await using var asB = api.CreateContext(b);
        Assert.Equal([ofB.SessionId], await asB.TestSessions.Select(s => s.Id).ToListAsync());
        Assert.All(await asB.TestSessionQuestions.ToListAsync(), q => Assert.Equal(ofB.SessionId, q.TestSessionId));
        Assert.All(await asB.Answers.ToListAsync(), x => Assert.Equal(ofB.SessionId, x.TestSessionId));
        Assert.Null(await asB.TestSessions.FirstOrDefaultAsync(s => s.Id == ofA.SessionId));
        Assert.False(await asB.TestSessionQuestions.AnyAsync(q => q.TestSessionId == ofA.SessionId));
        Assert.False(await asB.Answers.AnyAsync(x => x.TestSessionId == ofA.SessionId));

        await using var asA = api.CreateContext(a);
        Assert.Equal(ofA.SessionId, (await asA.TestSessions.SingleAsync()).Id);
        Assert.Single(await asA.TestSessionQuestions.ToListAsync());
        Assert.Single(await asA.Answers.ToListAsync());
    }

    [Fact]
    public async Task Query_without_an_account_sees_nothing()
    {
        await AddAnsweredTestAsync(await CreateAccountAsync());

        await using var anonymous = api.CreateContext(accountId: null);

        Assert.Empty(await anonymous.TestSessions.ToListAsync());
        Assert.Empty(await anonymous.TestSessionQuestions.ToListAsync());
        Assert.Empty(await anonymous.Answers.ToListAsync());
    }

    [Fact]
    public async Task Adding_a_test_without_an_account_throws()
    {
        var a = await CreateAccountAsync();
        var (articleId, _, _) = await AddArticleWithQuestionsAsync(a);

        await using var anonymous = api.CreateContext(accountId: null);
        anonymous.TestSessions.Add(NewSession(articleId, isPostAdd: true));

        await Assert.ThrowsAsync<InvalidOperationException>(() => anonymous.SaveChangesAsync());
    }

    [Fact]
    public async Task Changing_the_account_of_a_test_or_an_answer_throws()
    {
        var a = await CreateAccountAsync();
        var b = await CreateAccountAsync();
        var ofA = await AddAnsweredTestAsync(a);

        await using (var asA = api.CreateContext(a))
        {
            var session = await asA.TestSessions.SingleAsync(s => s.Id == ofA.SessionId);
            session.AccountId = b;

            await Assert.ThrowsAsync<InvalidOperationException>(() => asA.SaveChangesAsync());
        }

        await using (var asA = api.CreateContext(a))
        {
            var answer = await asA.Answers.SingleAsync(x => x.TestSessionId == ofA.SessionId);
            answer.AccountId = b;

            await Assert.ThrowsAsync<InvalidOperationException>(() => asA.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task A_second_post_add_test_for_an_article_is_rejected_by_the_database()
    {
        var a = await CreateAccountAsync();
        var (articleId, _, _) = await AddArticleWithQuestionsAsync(a);

        // The first one is completed, so only the post-add index can reject the second.
        await using (var db = api.CreateContext(a))
        {
            var first = NewSession(articleId, isPostAdd: true);
            first.CompletedAt = first.StartedAt;
            db.TestSessions.Add(first);
            await db.SaveChangesAsync();
        }

        await using (var db = api.CreateContext(a))
        {
            db.TestSessions.Add(NewSession(articleId, isPostAdd: true));

            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            AssertViolation(error, PostgresErrorCodes.UniqueViolation, "ix_test_sessions_article_id_post_add");
        }
    }

    [Fact]
    public async Task A_second_unfinished_test_for_an_article_is_rejected_by_the_database()
    {
        var a = await CreateAccountAsync();
        var (articleId, _, _) = await AddArticleWithQuestionsAsync(a);

        await using (var db = api.CreateContext(a))
        {
            db.TestSessions.Add(NewSession(articleId, isPostAdd: false));
            await db.SaveChangesAsync();
        }

        await using (var db = api.CreateContext(a))
        {
            db.TestSessions.Add(NewSession(articleId, isPostAdd: false));

            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            AssertViolation(error, PostgresErrorCodes.UniqueViolation, "ix_test_sessions_article_id_open");
        }
    }

    [Fact]
    public async Task A_second_open_session_for_an_account_is_rejected_by_the_database()
    {
        var a = await CreateAccountAsync();

        await using (var db = api.CreateContext(a))
        {
            db.TestSessions.Add(NewSession(articleId: null, isPostAdd: false));
            await db.SaveChangesAsync();
        }

        await using (var db = api.CreateContext(a))
        {
            db.TestSessions.Add(NewSession(articleId: null, isPostAdd: false));

            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            AssertViolation(error, PostgresErrorCodes.UniqueViolation, "ix_test_sessions_account_id_open_session");
        }

        // A completed session is outside the partial index, so the account can open the next one.
        await using (var db = api.CreateContext(a))
        {
            var open = await db.TestSessions.SingleAsync(s => s.ArticleId == null);
            open.CompletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }

        await using (var db = api.CreateContext(a))
        {
            db.TestSessions.Add(NewSession(articleId: null, isPostAdd: false));
            await db.SaveChangesAsync();
            Assert.Equal(2, await db.TestSessions.CountAsync(s => s.ArticleId == null));
        }
    }

    [Fact]
    public async Task Two_accounts_can_each_have_an_open_session()
    {
        var a = await CreateAccountAsync();
        var b = await CreateAccountAsync();

        await using (var asA = api.CreateContext(a))
        {
            asA.TestSessions.Add(NewSession(articleId: null, isPostAdd: false));
            await asA.SaveChangesAsync();
        }

        await using (var asB = api.CreateContext(b))
        {
            asB.TestSessions.Add(NewSession(articleId: null, isPostAdd: false));
            await asB.SaveChangesAsync();
            Assert.Equal(1, await asB.TestSessions.CountAsync());
        }
    }

    [Fact]
    public async Task A_post_add_session_without_an_article_is_rejected_by_the_database()
    {
        var a = await CreateAccountAsync();

        await using var db = api.CreateContext(a);
        db.TestSessions.Add(NewSession(articleId: null, isPostAdd: true));

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        AssertViolation(error, PostgresErrorCodes.CheckViolation, "ck_test_sessions_session_not_post_add");
    }

    [Fact]
    public async Task An_answer_to_a_question_outside_the_test_is_rejected_by_the_database()
    {
        var a = await CreateAccountAsync();
        var ofA = await AddAnsweredTestAsync(a);

        // A real question of the same article, but not one frozen into this test.
        await using var db = api.CreateContext(a);
        db.Answers.Add(NewAnswer(ofA.SessionId, ofA.QuestionOutsideTestId));

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        AssertViolation(error, PostgresErrorCodes.ForeignKeyViolation,
            "fk_answers_test_session_questions_test_session_id_question_id");
    }

    [Fact]
    public async Task A_second_answer_to_the_same_question_of_a_test_is_rejected_by_the_database()
    {
        var a = await CreateAccountAsync();
        var ofA = await AddAnsweredTestAsync(a);

        await using var db = api.CreateContext(a);
        db.Answers.Add(NewAnswer(ofA.SessionId, ofA.QuestionInTestId));

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        AssertViolation(error, PostgresErrorCodes.UniqueViolation, "ix_answers_test_session_id_question_id");
    }

    [Fact]
    public async Task Two_concurrent_answers_to_one_test_conflict_on_its_row_version()
    {
        var a = await CreateAccountAsync();
        var (articleId, first, second) = await AddArticleWithQuestionsAsync(a);
        Guid sessionId;
        await using (var db = api.CreateContext(a))
        {
            var session = NewSession(articleId, isPostAdd: true);
            db.TestSessions.Add(session);
            db.TestSessionQuestions.Add(new TestSessionQuestion { TestSessionId = session.Id, QuestionId = first, Position = 1 });
            db.TestSessionQuestions.Add(new TestSessionQuestion { TestSessionId = session.Id, QuestionId = second, Position = 2 });
            await db.SaveChangesAsync();
            sessionId = session.Id;
        }

        // Both requests read the test before either saves, as two tabs answering its last two questions would.
        await using var winner = api.CreateContext(a);
        await using var loser = api.CreateContext(a);
        var asWinner = await winner.TestSessions.SingleAsync(s => s.Id == sessionId);
        var asLoser = await loser.TestSessions.SingleAsync(s => s.Id == sessionId);

        winner.Answers.Add(NewAnswer(sessionId, first));
        asWinner.UpdatedAt = DateTimeOffset.UtcNow;
        await winner.SaveChangesAsync();

        loser.Answers.Add(NewAnswer(sessionId, second));
        asLoser.UpdatedAt = DateTimeOffset.UtcNow;
        asLoser.CompletedAt = DateTimeOffset.UtcNow;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => loser.SaveChangesAsync());

        await using var check = api.CreateContext(a);
        Assert.Equal([first], await check.Answers.Where(x => x.TestSessionId == sessionId).Select(x => x.QuestionId).ToListAsync());
        Assert.Null((await check.TestSessions.SingleAsync(s => s.Id == sessionId)).CompletedAt);
    }

    private static void AssertViolation(DbUpdateException error, string sqlState, string constraint)
    {
        var postgres = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal(sqlState, postgres.SqlState);
        Assert.Equal(constraint, postgres.ConstraintName);
    }

    // A null article is a cross-library session (S-05).
    private static TestSession NewSession(Guid? articleId, bool isPostAdd)
    {
        var now = DateTimeOffset.UtcNow;
        return new TestSession { ArticleId = articleId, IsPostAdd = isPostAdd, StartedAt = now, UpdatedAt = now };
    }

    private static Answer NewAnswer(Guid sessionId, Guid questionId) => new()
    {
        TestSessionId = sessionId,
        QuestionId = questionId,
        SelectedOptionIndex = 0,
        IsCorrect = true,
        IsPostAdd = true,
        AnsweredAt = DateTimeOffset.UtcNow,
    };

    // Owned rows carry a real FK to the account table, so each test account is a row in asp_net_users.
    private async Task<Guid> CreateAccountAsync()
    {
        await using var db = api.CreateContext();
        var email = ApiFactory.NewEmail();
        var account = new Account { Id = Guid.NewGuid(), UserName = email, Email = email };
        db.Users.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }

    // An article with two questions, written as that account.
    private async Task<(Guid ArticleId, Guid FirstQuestionId, Guid SecondQuestionId)> AddArticleWithQuestionsAsync(
        Guid accountId)
    {
        await using var db = api.CreateContext(accountId);
        var now = DateTimeOffset.UtcNow;
        var article = new Article
        {
            Title = "Article",
            Content = "Pasted text of the article.",
            GenerationStatus = GenerationStatus.Ready,
            CreatedAt = now,
            UpdatedAt = now,
        };
        for (var position = 0; position < 2; position++)
        {
            article.Questions.Add(new Question
            {
                Position = position,
                Text = $"Question {position}?",
                Options = ["A", "B", "C", "D"],
                CorrectOptionIndex = 0,
                CreatedAt = now,
            });
        }
        db.Articles.Add(article);
        await db.SaveChangesAsync();
        return (article.Id, article.Questions[0].Id, article.Questions[1].Id);
    }

    // A post-add test of a fresh article with its first question frozen in and answered; the second stays outside.
    private async Task<(Guid SessionId, Guid QuestionInTestId, Guid QuestionOutsideTestId)> AddAnsweredTestAsync(
        Guid accountId)
    {
        var (articleId, first, second) = await AddArticleWithQuestionsAsync(accountId);

        await using var db = api.CreateContext(accountId);
        var session = NewSession(articleId, isPostAdd: true);
        db.TestSessions.Add(session);
        db.TestSessionQuestions.Add(new TestSessionQuestion { TestSessionId = session.Id, QuestionId = first, Position = 1 });
        db.Answers.Add(NewAnswer(session.Id, first));
        await db.SaveChangesAsync();
        return (session.Id, first, second);
    }
}
