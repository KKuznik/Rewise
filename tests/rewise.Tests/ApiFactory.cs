using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using rewise.Data;
using rewise.Generation;
using rewise.Settings;
using Testcontainers.PostgreSql;
using Xunit;

namespace rewise.Tests;

// The real app over HTTP against a throwaway Postgres, one per test class (IClassFixture).
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    // Long enough for the Identity policy (min 12).
    public const string Password = "correct horse battery";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18") // must match docker-compose.yml
        .Build();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        // The fixture migrates, never the app (CLAUDE.md: no Database.Migrate() at startup).
        await using var db = CreateContext();
        await db.Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Program.cs reads the connection string before builder.Build(); ConfigureAppConfiguration
        // would arrive too late with minimal hosting, UseSetting does not.
        builder.UseSetting("ConnectionStrings:Rewise", _postgres.GetConnectionString());

        // No test talks to OpenAI: a fake model name passes ValidateOnStart, and the generator is the scriptable fake.
        // There is no app-wide key to set: a test that generates gives its account one (SeedApiKeyAsync).
        // The worker is off, so API tests stay deterministic; processor tests call GenerationProcessor directly.
        builder.UseSetting("OpenAI:Model", "test-model");
        builder.UseSetting("Generation:WorkerEnabled", "false");
        // Processor tests run the automatic retry straight away; the delay itself has its own test.
        builder.UseSetting("Generation:RetryDelaySeconds", "0");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IQuestionGenerator>();
            services.AddSingleton<FakeQuestionGenerator>();
            services.AddSingleton<IQuestionGenerator>(sp => sp.GetRequiredService<FakeQuestionGenerator>());
            // No test asks OpenAI about a key either: the settings endpoint gets the scriptable fake.
            services.RemoveAll<IApiKeyVerifier>();
            services.AddSingleton<FakeApiKeyVerifier>();
            services.AddSingleton<IApiKeyVerifier>(sp => sp.GetRequiredService<FakeApiKeyVerifier>());
        });
    }

    // Same provider and naming convention as Program.cs; no current account, as outside a request.
    public RewiseDbContext CreateContext() => CreateContext(accountId: null);

    // The migrated schema as seen by one account, as inside an /api request (or by nobody, when null).
    public RewiseDbContext CreateContext(Guid? accountId) =>
        new(new DbContextOptionsBuilder<RewiseDbContext>()
            .UseNpgsql(_postgres.GetConnectionString())
            .UseSnakeCaseNamingConvention()
            .Options,
            new CurrentAccount { Id = accountId });

    // The same container under another database name, for contexts that must not share the migrated schema.
    public string GetConnectionString(string database) =>
        new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = database }.ConnectionString;

    // Random, so tests sharing the container never collide on an email.
    public static string NewEmail() => $"user-{Guid.NewGuid():N}@example.test";

    public async Task<HttpResponseMessage> RegisterAsync(string email, string password)
    {
        using var client = CreateClient();
        return await client.PostAsJsonAsync("/api/auth/register", new { email, password });
    }

    public async Task<HttpResponseMessage> LoginAsync(string email, string password)
    {
        using var client = CreateClient();
        return await client.PostAsJsonAsync("/api/auth/login", new { email, password });
    }

    // Registers and logs in a fresh account; the tokens are returned for refresh/logout tests.
    public async Task<AccessTokenResponse> RegisterAndLoginAsync()
    {
        var email = NewEmail();

        using var register = await RegisterAsync(email, Password);
        register.EnsureSuccessStatusCode();

        using var login = await LoginAsync(email, Password);
        login.EnsureSuccessStatusCode();

        return await login.Content.ReadFromJsonAsync<AccessTokenResponse>()
            ?? throw new InvalidOperationException("Login returned no token response.");
    }

    public HttpClient CreateClient(string accessToken)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    public async Task<HttpClient> CreateAuthenticatedClientAsync()
    {
        var tokens = await RegisterAndLoginAsync();
        return CreateClient(tokens.AccessToken);
    }

    public const string SeededContent = "Seeded article content.";

    // A fresh logged-in account over HTTP, with its id for assertions through the barrier.
    public Task<Caller> CreateCallerAsync() => CreateCallerAsync(this);

    // The same through a derived host (WithWebHostBuilder, e.g. with a replaced service): registered and logged in
    // through `host`, so the bearer token is issued by the host that checks it; the database is this factory's.
    public async Task<Caller> CreateCallerAsync(WebApplicationFactory<Program> host)
    {
        ArgumentNullException.ThrowIfNull(host);

        var email = NewEmail();
        using var anonymous = host.CreateClient();
        using (var register = await anonymous.PostAsJsonAsync("/api/auth/register", new { email, password = Password }))
        {
            register.EnsureSuccessStatusCode();
        }

        using var login = await anonymous.PostAsJsonAsync("/api/auth/login", new { email, password = Password });
        login.EnsureSuccessStatusCode();
        var tokens = await login.Content.ReadFromJsonAsync<AccessTokenResponse>()
            ?? throw new InvalidOperationException("Login returned no token response.");

        Guid accountId;
        await using (var db = CreateContext())
        {
            accountId = await db.Users.Where(a => a.Email == email).Select(a => a.Id).SingleAsync();
        }

        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        return new Caller(client, accountId);
    }

    // An article in a given state, written as its owner, as the generation worker does.
    // Question at position p has CorrectOptionIndex p % 4. A non-null `excludedFromDrawAt` seeds it excluded (FR-006).
    // A fixed `id` and `title` keep the response identical across runs (contract fixtures).
    public async Task<Guid> SeedArticleAsync(
        Guid accountId, GenerationStatus status, DateTimeOffset? createdAt = null, int[]? questionPositions = null,
        DateTimeOffset? excludedFromDrawAt = null, Guid? id = null, string title = "Seeded")
    {
        var at = createdAt ?? DateTimeOffset.UtcNow;
        await using var db = CreateContext(accountId);
        var article = new Article
        {
            Id = id ?? Guid.Empty,
            Title = title,
            Content = SeededContent,
            GenerationStatus = status,
            GenerationAttempts = status == GenerationStatus.Failed ? 2 : 0,
            GenerationStartedAt = status == GenerationStatus.Queued ? null : at,
            GenerationError = status == GenerationStatus.Failed ? "Transient" : null,
            ExcludedFromDrawAt = excludedFromDrawAt,
            CreatedAt = at,
            UpdatedAt = at,
        };
        foreach (var position in questionPositions ?? [])
        {
            article.Questions.Add(new Question
            {
                Position = position,
                Text = $"Question {position}",
                Options = ["A", "B", "C", "D"],
                CorrectOptionIndex = position % 4,
                CreatedAt = at,
            });
        }
        db.Articles.Add(article);
        await db.SaveChangesAsync();
        return article.Id;
    }

    // The key every account gets from SeedApiKeyAsync unless a test passes its own; never sent anywhere (fake generator).
    public const string TestApiKey = "sk-test-key-not-used-0000";

    // Saves an account's model key as the settings endpoint does (AccountApiKeys, encrypted with this host's key ring),
    // so the generation processor and the add/retry key check see it. Through the barrier, as the account itself.
    public async Task SeedApiKeyAsync(Guid accountId, string apiKey = TestApiKey)
    {
        await using var db = CreateContext(accountId);
        var keys = new AccountApiKeys(db, Services.GetRequiredService<IDataProtectionProvider>(), TimeProvider.System);
        if (await keys.SaveAsync(apiKey, CancellationToken.None) != AccountApiKeySaveResult.Saved)
        {
            throw new InvalidOperationException("Seeding the account's API key lost a race.");
        }
    }

    // Removes an account's model key as the settings endpoint does.
    public async Task RemoveApiKeyAsync(Guid accountId)
    {
        await using var db = CreateContext(accountId);
        var keys = new AccountApiKeys(db, Services.GetRequiredService<IDataProtectionProvider>(), TimeProvider.System);
        await keys.RemoveAsync(CancellationToken.None);
    }

    // Replaces an account's stored ciphertext with one no key ring can decrypt (as after a lost ring), keeping the row:
    // the settings status still says the key is set. Through the barrier, as the account itself.
    public async Task CorruptApiKeyAsync(Guid accountId)
    {
        await using var db = CreateContext(accountId);
        var key = await db.AccountApiKeys.SingleAsync();
        key.ProtectedKey = "not-a-data-protection-payload";
        await db.SaveChangesAsync();
    }

    // A fresh logged-in account that already has a model key: it can add and retry articles.
    public async Task<Caller> CreateCallerWithApiKeyAsync(WebApplicationFactory<Program>? host = null)
    {
        var caller = await CreateCallerAsync(host ?? this);
        await SeedApiKeyAsync(caller.AccountId);
        return caller;
    }

    // Owned rows carry a real FK to the account table, so each generation-test account is a row in asp_net_users.
    public async Task<Guid> CreateAccountRowAsync()
    {
        await using var db = CreateContext();
        var email = NewEmail();
        var account = new Account { Id = Guid.NewGuid(), UserName = email, Email = email };
        db.Users.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }

    // The same, with a model key saved: the generation processor can call the (fake) model for its articles.
    public async Task<Guid> CreateAccountRowWithApiKeyAsync(string apiKey = TestApiKey)
    {
        var account = await CreateAccountRowAsync();
        await SeedApiKeyAsync(account, apiKey);
        return account;
    }

    // A generation job as the add endpoint leaves it (or in a given state), written as its owner.
    public async Task<Guid> SeedGenerationJobAsync(
        Guid accountId, string title, string content, DateTimeOffset at,
        GenerationStatus status = GenerationStatus.Queued, DateTimeOffset? startedAt = null, int attempts = 0)
    {
        await using var db = CreateContext(accountId);
        var article = new Article
        {
            Title = title,
            Content = content,
            GenerationStatus = status,
            GenerationAttempts = attempts,
            GenerationStartedAt = startedAt,
            CreatedAt = at,
            UpdatedAt = at,
        };
        db.Articles.Add(article);
        await db.SaveChangesAsync();
        return article.Id;
    }

    // Bounded, so a processor that keeps finding work fails the test instead of hanging it.
    public static async Task DrainGenerationQueueAsync(GenerationProcessor processor)
    {
        for (var i = 0; i < 100; i++)
        {
            if (!await processor.ProcessNextAsync(CancellationToken.None))
            {
                return;
            }
        }
        throw new InvalidOperationException("The generation queue did not drain.");
    }

    // `count` add requests of one seeded article at `requestedAt`, written as its owner: they fill the daily limit.
    public async Task SeedRequestsAsync(Guid accountId, Guid articleId, int count, DateTimeOffset requestedAt)
    {
        await using var db = CreateContext(accountId);
        for (var i = 0; i < count; i++)
        {
            db.GenerationRequests.Add(new GenerationRequest
            {
                ArticleId = articleId,
                Kind = GenerationRequestKind.Add,
                RequestedAt = requestedAt,
            });
        }
        await db.SaveChangesAsync();
    }

    // A Ready article with 5 questions and a completed post-add test: the article is in the session pool.
    public async Task<Guid> SeedQualifyingArticleAsync(Guid accountId)
    {
        var article = await SeedArticleAsync(accountId, GenerationStatus.Ready, questionPositions: [1, 2, 3, 4, 5]);
        var at = DateTimeOffset.UtcNow;
        await SeedTestSessionAsync(accountId, article, isPostAdd: true, at, completedAt: at, correct: 5, incorrect: 0);
        return article;
    }

    // A test of a seeded article, written as its owner with a chosen clock and score: all the article's questions
    // are frozen in position order, the first `correct` answered correctly and the next `incorrect` wrongly.
    // Answers copy is_post_add from the test, as the answer endpoint does. A fixed `id` keeps responses stable.
    public async Task<Guid> SeedTestSessionAsync(
        Guid accountId, Guid articleId, bool isPostAdd, DateTimeOffset startedAt, DateTimeOffset? completedAt,
        int correct, int incorrect, Guid? id = null)
    {
        await using var db = CreateContext(accountId);
        var questions = await db.Questions
            .Where(q => q.ArticleId == articleId)
            .OrderBy(q => q.Position)
            .ToListAsync();
        if (questions.Count < correct + incorrect)
        {
            throw new ArgumentException($"The article has {questions.Count} questions, fewer than {correct + incorrect} answers.");
        }

        var session = new TestSession
        {
            Id = id ?? Guid.Empty,
            ArticleId = articleId,
            IsPostAdd = isPostAdd,
            StartedAt = startedAt,
            UpdatedAt = completedAt ?? startedAt,
            CompletedAt = completedAt,
        };
        db.TestSessions.Add(session);
        for (var i = 0; i < questions.Count; i++)
        {
            db.TestSessionQuestions.Add(new TestSessionQuestion
            {
                TestSessionId = session.Id,
                QuestionId = questions[i].Id,
                Position = i + 1,
            });
        }
        for (var i = 0; i < correct + incorrect; i++)
        {
            var question = questions[i];
            var isCorrect = i < correct;
            db.Answers.Add(new Answer
            {
                TestSessionId = session.Id,
                QuestionId = question.Id,
                SelectedOptionIndex = isCorrect ? question.CorrectOptionIndex : (question.CorrectOptionIndex + 1) % 4,
                IsCorrect = isCorrect,
                IsPostAdd = session.IsPostAdd,
                AnsweredAt = completedAt ?? startedAt,
            });
        }
        await db.SaveChangesAsync();
        return session.Id;
    }

    // A completed test of a seeded article with per-question history: all the article's questions are frozen in
    // position order, and only the positions in `correctByPosition` are answered, right (true) or wrong (false), at
    // `answeredAt`. Answers copy is_post_add from the test, as the answer endpoint does. Completed, so any number of
    // non-post-add tests of one article can be seeded (one post-add and one open test per article are the limits).
    // Deliberately "completed with only some answers", a state the answer endpoint never produces: it exists only to
    // shape the pool's answer history, so do not use it where a test reads a test's result or answer counts.
    public async Task<Guid> SeedAnswersAsync(
        Guid accountId, Guid articleId, bool isPostAdd, DateTimeOffset answeredAt,
        IReadOnlyDictionary<int, bool> correctByPosition)
    {
        await using var db = CreateContext(accountId);
        var questions = await db.Questions
            .Where(q => q.ArticleId == articleId)
            .OrderBy(q => q.Position)
            .ToListAsync();

        var session = new TestSession
        {
            ArticleId = articleId,
            IsPostAdd = isPostAdd,
            StartedAt = answeredAt,
            UpdatedAt = answeredAt,
            CompletedAt = answeredAt,
        };
        db.TestSessions.Add(session);
        for (var i = 0; i < questions.Count; i++)
        {
            db.TestSessionQuestions.Add(new TestSessionQuestion
            {
                TestSessionId = session.Id,
                QuestionId = questions[i].Id,
                Position = i + 1,
            });
        }
        foreach (var (position, isCorrect) in correctByPosition)
        {
            var question = questions.SingleOrDefault(q => q.Position == position)
                ?? throw new ArgumentException($"The article has no question at position {position}.", nameof(correctByPosition));
            db.Answers.Add(NewAnswer(session, question, isCorrect, answeredAt));
        }
        await db.SaveChangesAsync();
        return session.Id;
    }

    // A completed cross-library session with the given questions frozen and each answered, right (true) or wrong
    // (false), at `answeredAt`; never post-add, as the session endpoint writes it.
    public async Task<Guid> SeedSessionAnswersAsync(
        Guid accountId, DateTimeOffset answeredAt, IReadOnlyDictionary<Guid, bool> correctByQuestion)
    {
        await using var db = CreateContext(accountId);
        var ids = correctByQuestion.Keys.ToList();
        var questions = await db.Questions.Where(q => ids.Contains(q.Id)).ToListAsync();
        if (questions.Count != ids.Count)
        {
            throw new ArgumentException("Every question of the session must belong to the account.", nameof(correctByQuestion));
        }

        var session = new TestSession
        {
            ArticleId = null,
            IsPostAdd = false,
            StartedAt = answeredAt,
            UpdatedAt = answeredAt,
            CompletedAt = answeredAt,
        };
        db.TestSessions.Add(session);
        for (var i = 0; i < questions.Count; i++)
        {
            db.TestSessionQuestions.Add(new TestSessionQuestion
            {
                TestSessionId = session.Id,
                QuestionId = questions[i].Id,
                Position = i + 1,
            });
            db.Answers.Add(NewAnswer(session, questions[i], correctByQuestion[questions[i].Id], answeredAt));
        }
        await db.SaveChangesAsync();
        return session.Id;
    }

    // An open cross-library session with a fixed id: the article's questions frozen in position order, no answers yet;
    // never post-add, as the session endpoint writes it. The endpoint draws its questions at random, so it cannot seed this.
    public async Task<Guid> SeedOpenSessionAsync(Guid accountId, Guid id, Guid articleId, DateTimeOffset startedAt)
    {
        await using var db = CreateContext(accountId);
        var questions = await db.Questions
            .Where(q => q.ArticleId == articleId)
            .OrderBy(q => q.Position)
            .ToListAsync();

        var session = new TestSession
        {
            Id = id,
            ArticleId = null,
            IsPostAdd = false,
            StartedAt = startedAt,
            UpdatedAt = startedAt,
            CompletedAt = null,
        };
        db.TestSessions.Add(session);
        for (var i = 0; i < questions.Count; i++)
        {
            db.TestSessionQuestions.Add(new TestSessionQuestion
            {
                TestSessionId = session.Id,
                QuestionId = questions[i].Id,
                Position = i + 1,
            });
        }
        await db.SaveChangesAsync();
        return session.Id;
    }

    private static Answer NewAnswer(TestSession session, Question question, bool isCorrect, DateTimeOffset answeredAt) =>
        new()
        {
            TestSessionId = session.Id,
            QuestionId = question.Id,
            SelectedOptionIndex = isCorrect ? question.CorrectOptionIndex : (question.CorrectOptionIndex + 1) % 4,
            IsCorrect = isCorrect,
            IsPostAdd = session.IsPostAdd,
            AnsweredAt = answeredAt,
        };
}

// A logged-in client plus its account id, for assertions through the barrier.
public sealed record Caller(HttpClient Client, Guid AccountId) : IDisposable
{
    public void Dispose() => Client.Dispose();
}
