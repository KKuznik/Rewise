using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using rewise.Data;
using Xunit;

namespace rewise.Tests;

// The FR-003 barrier on the real migrated schema: articles, questions and generation requests.
public sealed class ArticleIsolationTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Each_account_sees_only_its_own_articles_questions_and_requests()
    {
        var a = await CreateAccountAsync();
        var b = await CreateAccountAsync();
        var articleOfA = await AddArticleWithQuestionAsync(a);
        var articleOfB = await AddArticleWithQuestionAsync(b);

        await using var asB = api.CreateContext(b);
        Assert.Equal([articleOfB], await asB.Articles.Select(x => x.Id).ToListAsync());
        Assert.All(await asB.Questions.ToListAsync(), q => Assert.Equal(articleOfB, q.ArticleId));
        Assert.All(await asB.GenerationRequests.ToListAsync(), r => Assert.Equal(articleOfB, r.ArticleId));
        Assert.Null(await asB.Articles.FirstOrDefaultAsync(x => x.Id == articleOfA));
        Assert.False(await asB.Questions.AnyAsync(q => q.ArticleId == articleOfA));
        Assert.False(await asB.GenerationRequests.AnyAsync(r => r.ArticleId == articleOfA));

        // An Include runs through the same filter.
        await using var asA = api.CreateContext(a);
        var own = await asA.Articles.Include(x => x.Questions).SingleAsync();
        Assert.Equal(articleOfA, own.Id);
        Assert.Single(own.Questions);
    }

    [Fact]
    public async Task List_and_details_carry_only_the_callers_test_summaries()
    {
        using var a = await api.CreateCallerAsync();
        using var b = await api.CreateCallerAsync();
        var start = DateTimeOffset.UtcNow.AddHours(-2);
        var articleOfA = await api.SeedArticleAsync(a.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3]);
        var completedOfA = await api.SeedTestSessionAsync(a.AccountId, articleOfA, isPostAdd: true, start, start.AddMinutes(5), 2, 1);
        var openOfA = await api.SeedTestSessionAsync(a.AccountId, articleOfA, isPostAdd: false, start.AddHours(1), null, 1, 0);
        var articleOfB = await api.SeedArticleAsync(b.AccountId, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4]);
        var completedOfB = await api.SeedTestSessionAsync(b.AccountId, articleOfB, isPostAdd: true, start, start.AddMinutes(5), 0, 4);
        await api.SeedTestSessionAsync(b.AccountId, articleOfB, isPostAdd: false, start.AddMinutes(10), start.AddMinutes(20), 4, 0);
        var openOfB = await api.SeedTestSessionAsync(b.AccountId, articleOfB, isPostAdd: false, start.AddHours(1), null, 0, 0);

        using var response = await a.Client.GetAsync("/api/articles");
        var json = await response.Content.ReadAsStringAsync();
        using var foreignDetails = await a.Client.GetAsync($"/api/articles/{articleOfB}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var list = JsonDocument.Parse(json);
        var item = Assert.Single(list.RootElement.EnumerateArray());
        Assert.Equal(articleOfA, item.GetProperty("id").GetGuid());
        Assert.Equal(3, item.GetProperty("questionCount").GetInt32());
        Assert.Equal(openOfA, item.GetProperty("openTestId").GetGuid());
        var last = item.GetProperty("lastCompletedTest");
        Assert.Equal(completedOfA, last.GetProperty("id").GetGuid());
        Assert.Equal(2, last.GetProperty("correctCount").GetInt32());
        Assert.Equal(1, last.GetProperty("incorrectCount").GetInt32());
        Assert.DoesNotContain(articleOfB.ToString(), json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(completedOfB.ToString(), json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(openOfB.ToString(), json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.NotFound, foreignDetails.StatusCode);

        using var own = await a.Client.GetFromJsonAsync<JsonDocument>($"/api/articles/{articleOfA}");
        Assert.NotNull(own);
        Assert.Equal(openOfA, own.RootElement.GetProperty("openTestId").GetGuid());
        Assert.Equal(1, own.RootElement.GetProperty("completedTestCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, own.RootElement.GetProperty("lastTest").ValueKind);
    }

    [Fact]
    public async Task Excluding_another_accounts_article_returns_404_and_its_list_does_not_reveal_the_state()
    {
        using var owner = await api.CreateCallerAsync();
        using var other = await api.CreateCallerAsync();
        var excludedAt = DateTimeOffset.UtcNow.AddDays(-1);
        var excludedOfOwner = await api.SeedArticleAsync(owner.AccountId, GenerationStatus.Ready, questionPositions: [1, 2],
            excludedFromDrawAt: excludedAt);
        var includedOfOwner = await api.SeedArticleAsync(owner.AccountId, GenerationStatus.Ready, questionPositions: [1, 2]);
        var ownOfOther = await api.SeedArticleAsync(other.AccountId, GenerationStatus.Ready, questionPositions: [1, 2]);

        using var include = await other.Client.PutAsJsonAsync($"/api/articles/{excludedOfOwner}/exclusion", new { excluded = false });
        using var exclude = await other.Client.PutAsJsonAsync($"/api/articles/{includedOfOwner}/exclusion", new { excluded = true });

        Assert.Equal(HttpStatusCode.NotFound, include.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, exclude.StatusCode);
        await using (var asOwner = api.CreateContext(owner.AccountId))
        {
            var stored = await asOwner.Articles.ToDictionaryAsync(a => a.Id, a => a.ExcludedFromDrawAt);
            Assert.NotNull(stored[excludedOfOwner]);
            Assert.Equal(excludedAt, stored[excludedOfOwner].GetValueOrDefault(), TimeSpan.FromMilliseconds(1));
            Assert.Null(stored[includedOfOwner]);
        }

        using var response = await other.Client.GetAsync("/api/articles");
        var json = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var list = JsonDocument.Parse(json);
        var item = Assert.Single(list.RootElement.EnumerateArray());
        Assert.Equal(ownOfOther, item.GetProperty("id").GetGuid());
        Assert.False(item.GetProperty("excluded").GetBoolean());
        Assert.DoesNotContain(excludedOfOwner.ToString(), json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(includedOfOwner.ToString(), json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Query_without_an_account_sees_nothing()
    {
        await AddArticleWithQuestionAsync(await CreateAccountAsync());

        await using var anonymous = api.CreateContext(accountId: null);

        Assert.Empty(await anonymous.Articles.ToListAsync());
        Assert.Empty(await anonymous.Questions.ToListAsync());
        Assert.Empty(await anonymous.GenerationRequests.ToListAsync());
    }

    [Fact]
    public async Task Adding_an_article_without_an_account_throws()
    {
        await using var anonymous = api.CreateContext(accountId: null);
        anonymous.Articles.Add(NewArticle());

        await Assert.ThrowsAsync<InvalidOperationException>(() => anonymous.SaveChangesAsync());
    }

    [Fact]
    public async Task Updating_another_accounts_article_throws()
    {
        var a = await CreateAccountAsync();
        var b = await CreateAccountAsync();
        var articleOfA = await AddArticleWithQuestionAsync(a);

        // Attach bypasses the query filter: B names A's row by id without ever reading it.
        await using (var asB = api.CreateContext(b))
        {
            var forged = NewArticle();
            forged.Id = articleOfA;
            forged.AccountId = a;
            forged.Title = "Taken over";
            asB.Articles.Update(forged);

            await Assert.ThrowsAsync<InvalidOperationException>(() => asB.SaveChangesAsync());
        }

        await using var asA = api.CreateContext(a);
        Assert.Equal("Article", (await asA.Articles.SingleAsync(x => x.Id == articleOfA)).Title);
    }

    [Fact]
    public async Task Changing_another_accounts_question_throws()
    {
        var a = await CreateAccountAsync();
        var b = await CreateAccountAsync();
        var articleOfA = await AddArticleWithQuestionAsync(a);

        Question questionOfA;
        await using (var asA = api.CreateContext(a))
        {
            questionOfA = await asA.Questions.AsNoTracking().SingleAsync(q => q.ArticleId == articleOfA);
        }

        await using (var asB = api.CreateContext(b))
        {
            asB.Questions.Attach(questionOfA);
            questionOfA.CorrectOptionIndex = 3;

            await Assert.ThrowsAsync<InvalidOperationException>(() => asB.SaveChangesAsync());
        }

        await using (var asB = api.CreateContext(b))
        {
            asB.Questions.Remove(new Question
            {
                Id = questionOfA.Id,
                AccountId = a,
                ArticleId = articleOfA,
                Text = "",
                Options = [],
            });

            await Assert.ThrowsAsync<InvalidOperationException>(() => asB.SaveChangesAsync());
        }

        await using var check = api.CreateContext(a);
        Assert.Equal(0, (await check.Questions.SingleAsync(q => q.Id == questionOfA.Id)).CorrectOptionIndex);
    }

    [Fact]
    public async Task Changing_an_articles_account_throws()
    {
        var a = await CreateAccountAsync();
        var b = await CreateAccountAsync();
        var articleOfA = await AddArticleWithQuestionAsync(a);

        await using var asA = api.CreateContext(a);
        var article = await asA.Articles.SingleAsync(x => x.Id == articleOfA);
        article.AccountId = b;

        await Assert.ThrowsAsync<InvalidOperationException>(() => asA.SaveChangesAsync());
    }

    [Fact]
    public async Task Status_and_kind_are_stored_as_strings_and_options_as_an_array()
    {
        var a = await CreateAccountAsync();
        var articleId = await AddArticleWithQuestionAsync(a);

        // Test-only raw SQL: checks the column representation, not owned data access in app code.
        await using var db = api.CreateContext(a);
        var status = await db.Database
            .SqlQuery<string>($"select generation_status as \"Value\" from articles where id = {articleId}")
            .SingleAsync();
        var kind = await db.Database
            .SqlQuery<string>($"select kind as \"Value\" from generation_requests where article_id = {articleId}")
            .SingleAsync();
        Assert.Equal("Queued", status);
        Assert.Equal("Add", kind);

        var question = await db.Questions.SingleAsync(q => q.ArticleId == articleId);
        Assert.Equal(["A", "B", "C", "D"], question.Options);
    }

    private static Article NewArticle()
    {
        var now = DateTimeOffset.UtcNow;
        return new Article
        {
            Title = "Article",
            Content = "Pasted text of the article.",
            GenerationStatus = GenerationStatus.Queued,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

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

    // One article with one question and its Add request, written as that account in a single SaveChanges.
    private async Task<Guid> AddArticleWithQuestionAsync(Guid accountId)
    {
        await using var db = api.CreateContext(accountId);
        var article = NewArticle();
        article.Questions.Add(new Question
        {
            Position = 0,
            Text = "Which option?",
            Options = ["A", "B", "C", "D"],
            CorrectOptionIndex = 0,
            CreatedAt = article.CreatedAt,
        });
        db.Articles.Add(article);
        db.GenerationRequests.Add(new GenerationRequest
        {
            ArticleId = article.Id,
            Kind = GenerationRequestKind.Add,
            RequestedAt = article.CreatedAt,
        });
        await db.SaveChangesAsync();
        return article.Id;
    }
}
