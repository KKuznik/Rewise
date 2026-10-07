using System.Collections.Concurrent;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using rewise.Data;
using rewise.Generation;
using Xunit;

namespace rewise.Tests;

// What the generation job writes to the log, on the real host: one line per failure, Warning while the article goes
// back to the queue and Error once it ends Failed, the cause in the line, and a generator bug as an Error with exception
// types and stack frames. The article's title, content and every exception message carry LEAK-MARKER; no captured
// message or state value may contain it. Lines are matched by the ArticleId state value, so an earlier test's leftovers
// drained here do not count.
public sealed class GenerationLoggingTests(ApiFactory api) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private const string LeakMarker = "LEAK-MARKER";

    private const string ArticleContent = $"{LeakMarker}: the pasted article text, which must never reach the log.";

    private readonly CapturingLoggerProvider _capture = new();

    private WebApplicationFactory<Program>? _host;

    private WebApplicationFactory<Program> Host => _host ?? throw new InvalidOperationException("The host is not initialised.");

    private FakeQuestionGenerator Fake => Host.Services.GetRequiredService<FakeQuestionGenerator>();

    private GenerationProcessor Processor => Host.Services.GetRequiredService<GenerationProcessor>();

    private GenerationOptions Settings => Host.Services.GetRequiredService<IOptions<GenerationOptions>>().Value;

    // Anything an earlier test left queued is processed (unscripted, so it succeeds) before this test seeds its own.
    public Task InitializeAsync()
    {
        _host = api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<ILoggerProvider>(_capture)));
        return DrainAsync();
    }

    public async Task DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_permanent_failure_is_one_error_with_its_cause()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        Fake.Script(title, FakeQuestionGenerator.Fail(QuestionGenerationErrorCategory.Permanent));
        var id = await SeedArticleAsync(owner, title);

        await DrainAsync();

        var entries = EntriesFor(id);
        var failed = Assert.Single(entries, e => e.EventId == GenerationLogEvents.GenerationFailed.Id);
        Assert.Equal(LogLevel.Error, failed.Level);
        Assert.Equal("Scripted Permanent failure.", failed.Value("Reason"));
        Assert.Equal(nameof(QuestionGenerationErrorCategory.Permanent), failed.Value("Category"));
        Assert.DoesNotContain(entries, e => e.EventId == GenerationLogEvents.GenerationRequeued.Id);
        AssertNoLeak();
    }

    [Fact]
    public async Task A_transient_failure_then_success_is_one_warning_and_no_error()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        Fake.Script(title, FakeQuestionGenerator.Fail(QuestionGenerationErrorCategory.Transient));
        var id = await SeedArticleAsync(owner, title);

        await DrainAsync();

        var entries = EntriesFor(id);
        var requeued = Assert.Single(entries, e => e.EventId == GenerationLogEvents.GenerationRequeued.Id);
        Assert.Equal(LogLevel.Warning, requeued.Level);
        Assert.Equal("Scripted Transient failure.", requeued.Value("Reason"));
        Assert.Equal(nameof(GenerationStatus.Queued), requeued.Value("Status"));
        Assert.Single(entries, e => e.EventId == GenerationLogEvents.GenerationReady.Id);
        Assert.DoesNotContain(entries, e => e.Level >= LogLevel.Error);
        AssertNoLeak();
    }

    [Fact]
    public async Task Invalid_output_twice_is_a_warning_then_an_error_with_the_validator_cause()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        var bad = FakeQuestionGenerator.ValidSet(4);
        Fake.Script(title, FakeQuestionGenerator.Return(bad), FakeQuestionGenerator.Return(bad));
        var id = await SeedArticleAsync(owner, title);

        await DrainAsync();

        var reason = $"Expected {Settings.MinQuestions}-{Settings.MaxQuestions} questions, got 4.";
        var failures = FailuresFor(id);
        Assert.Collection(failures,
            requeued =>
            {
                Assert.Equal(GenerationLogEvents.GenerationRequeued.Id, requeued.EventId);
                Assert.Equal(LogLevel.Warning, requeued.Level);
                Assert.Equal(reason, requeued.Value("Reason"));
            },
            failed =>
            {
                Assert.Equal(GenerationLogEvents.GenerationFailed.Id, failed.EventId);
                Assert.Equal(LogLevel.Error, failed.Level);
                Assert.Equal(reason, failed.Value("Reason"));
                Assert.Equal(nameof(QuestionGenerationErrorCategory.InvalidOutput), failed.Value("Category"));
            });
        AssertNoLeak();
    }

    [Fact]
    public async Task An_unexpected_exception_is_logged_as_a_bug_with_types_and_stack_but_no_message()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        Fake.ScriptAsync(title, FakeQuestionGenerator.Throw(Bug()), FakeQuestionGenerator.Throw(Bug()));
        var id = await SeedArticleAsync(owner, title);

        await DrainAsync();

        var entries = EntriesFor(id);
        var bugs = entries.Where(e => e.EventId == GenerationLogEvents.GeneratorUnexpectedException.Id).ToList();
        Assert.Equal(2, bugs.Count);
        Assert.All(bugs, bug =>
        {
            Assert.Equal(LogLevel.Error, bug.Level);
            Assert.Contains(typeof(InvalidOperationException).FullName ?? "", bug.Value("ExceptionTypes"));
            Assert.Contains(typeof(FormatException).FullName ?? "", bug.Value("ExceptionTypes"));
            Assert.False(string.IsNullOrWhiteSpace(bug.Value("StackTrace")));
            // One line of text: the stack lives only in the state, so a plain console formatter keeps one record.
            Assert.DoesNotContain('\n', bug.Message);
            Assert.Null(bug.Exception);
        });

        Assert.Collection(FailuresFor(id),
            requeued =>
            {
                Assert.Equal(GenerationLogEvents.GenerationRequeued.Id, requeued.EventId);
                Assert.Equal("unexpected InvalidOperationException", requeued.Value("Reason"));
            },
            failed =>
            {
                Assert.Equal(GenerationLogEvents.GenerationFailed.Id, failed.EventId);
                Assert.Equal(LogLevel.Error, failed.Level);
                Assert.Equal("unexpected InvalidOperationException", failed.Value("Reason"));
            });
        AssertNoLeak();
    }

    [Fact]
    public async Task An_abandoned_article_without_attempts_left_is_an_error_with_its_cause()
    {
        var owner = await CreateAccountAsync();
        var title = NewTitle();
        var abandonedAt = DateTimeOffset.UtcNow.AddMinutes(-Settings.LeaseMinutes - 1);
        var id = await SeedArticleAsync(owner, title, GenerationStatus.Generating, startedAt: abandonedAt, attempts: Settings.MaxAttempts);

        Assert.True(await Processor.ProcessNextAsync(CancellationToken.None));

        var failed = Assert.Single(FailuresFor(id));
        Assert.Equal(GenerationLogEvents.GenerationFailed.Id, failed.EventId);
        Assert.Equal(LogLevel.Error, failed.Level);
        Assert.Equal("attempts exhausted by abandoned runs", failed.Value("Reason"));
        Assert.Equal(0, Fake.CallsFor(title));
        AssertNoLeak();
    }

    [Fact]
    public async Task A_rejected_account_key_is_one_error_and_the_key_never_reaches_the_log()
    {
        // The account's own key carries the marker: no line, success or failure, may quote it.
        var owner = await api.CreateAccountRowWithApiKeyAsync(KeyWithMarker());
        var title = NewTitle();
        Fake.Script(title, FakeQuestionGenerator.Fail(QuestionGenerationErrorCategory.ApiKeyRejected));
        var id = await SeedArticleAsync(owner, title);
        var succeeded = NewTitle();
        var readyId = await SeedArticleAsync(owner, succeeded);

        await DrainAsync();

        var failed = Assert.Single(FailuresFor(id));
        Assert.Equal(GenerationLogEvents.GenerationFailed.Id, failed.EventId);
        Assert.Equal(LogLevel.Error, failed.Level);
        Assert.Equal(nameof(QuestionGenerationErrorCategory.ApiKeyRejected), failed.Value("Category"));
        Assert.Single(EntriesFor(readyId), e => e.EventId == GenerationLogEvents.GenerationReady.Id);
        AssertNoLeak();
    }

    [Fact]
    public async Task A_missing_account_key_is_one_error_without_a_model_call()
    {
        var owner = await api.CreateAccountRowAsync();
        var title = NewTitle();
        var id = await SeedArticleAsync(owner, title);

        await DrainAsync();

        var failed = Assert.Single(FailuresFor(id));
        Assert.Equal(GenerationLogEvents.GenerationFailed.Id, failed.EventId);
        Assert.Equal(LogLevel.Error, failed.Level);
        Assert.Equal(nameof(QuestionGenerationErrorCategory.ApiKeyMissing), failed.Value("Category"));
        Assert.Equal("the account has no usable API key", failed.Value("Reason"));
        Assert.Equal(0, Fake.CallsFor(title));
        AssertNoLeak();
    }

    [Fact]
    public async Task An_undecryptable_account_key_is_api_key_missing_with_its_own_reason()
    {
        var owner = await api.CreateAccountRowAsync();
        await api.SeedApiKeyAsync(owner, KeyWithMarker());
        await api.CorruptApiKeyAsync(owner);
        var title = NewTitle();
        var id = await SeedArticleAsync(owner, title);

        await DrainAsync();

        var failed = Assert.Single(FailuresFor(id));
        Assert.Equal(GenerationLogEvents.GenerationFailed.Id, failed.EventId);
        Assert.Equal(nameof(QuestionGenerationErrorCategory.ApiKeyMissing), failed.Value("Category"));
        Assert.Equal("the account's stored API key cannot be decrypted", failed.Value("Reason"));
        Assert.Equal(0, Fake.CallsFor(title));
        AssertNoLeak();
    }

    private static string KeyWithMarker() => $"sk-{LeakMarker}-{Guid.NewGuid():N}";

    // Created per call, so each attempt throws its own instance with its own stack.
    private static InvalidOperationException Bug() =>
        new($"{LeakMarker} outer message", new FormatException($"{LeakMarker} inner"));

    private static string NewTitle() => $"{LeakMarker} article {Guid.NewGuid():N}";

    private List<CapturedLog> EntriesFor(Guid articleId) =>
        _capture.Entries.Where(e => e.Value("ArticleId") == articleId.ToString()).ToList();

    // The once-per-failure lines (re-queued or failed), in the order they were written.
    private List<CapturedLog> FailuresFor(Guid articleId) =>
        EntriesFor(articleId)
            .Where(e => e.EventId == GenerationLogEvents.GenerationRequeued.Id || e.EventId == GenerationLogEvents.GenerationFailed.Id)
            .ToList();

    private void AssertNoLeak()
    {
        Assert.All(_capture.Entries, entry =>
        {
            Assert.DoesNotContain(LeakMarker, entry.Message);
            Assert.All(entry.State, pair => Assert.DoesNotContain(LeakMarker, pair.Value?.ToString() ?? ""));
            // A console formatter prints a passed exception with every inner message, so none is passed at all.
            Assert.Null(entry.Exception);
        });
    }

    private Task DrainAsync() => ApiFactory.DrainGenerationQueueAsync(Processor);

    // Owned rows carry a real FK to the account table, so each test account is a row in asp_net_users.
    private Task<Guid> CreateAccountAsync() => api.CreateAccountRowWithApiKeyAsync();

    // An article written as its owner, as the add endpoint does.
    private Task<Guid> SeedArticleAsync(
        Guid accountId, string title, GenerationStatus status = GenerationStatus.Queued, DateTimeOffset? startedAt = null, int attempts = 0) =>
        api.SeedGenerationJobAsync(accountId, title, ArticleContent, startedAt ?? DateTimeOffset.UtcNow, status, startedAt, attempts);

    // One log call as the console formatter would see it: the rendered message and the structured values.
    private sealed record CapturedLog(
        LogLevel Level, int EventId, string Message, IReadOnlyList<KeyValuePair<string, object?>> State, Exception? Exception)
    {
        public string? Value(string key) =>
            State.Where(pair => pair.Key == key).Select(pair => pair.Value?.ToString()).FirstOrDefault();
    }

    // Collects the rewise.Generation.* categories. Thread-safe: the processor may log from any thread.
    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<CapturedLog> _entries = new();

        public IReadOnlyList<CapturedLog> Entries => _entries.ToList();

        public ILogger CreateLogger(string categoryName) =>
            categoryName.StartsWith("rewise.Generation.", StringComparison.Ordinal)
                ? new CapturingLogger(_entries)
                : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(ConcurrentQueue<CapturedLog> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var values = state as IReadOnlyList<KeyValuePair<string, object?>> ?? [];
                entries.Enqueue(new CapturedLog(logLevel, eventId.Id, formatter(state, exception), values.ToList(), exception));
            }
        }
    }
}
