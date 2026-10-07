using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using rewise.Api;
using rewise.Data;
using rewise.Generation;
using rewise.Settings;
using Xunit;

namespace rewise.Tests;

// The account's own OpenAI key over HTTP: status, a save checked with OpenAI (FakeApiKeyVerifier), a remove,
// the per-account limit on save attempts, and the key never coming back in a response or a log line.
public sealed class SettingsEndpointsTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const string Path = "/api/settings/api-key";
    private const string LeakMarker = "LEAK-MARKER";

    private FakeApiKeyVerifier Verifier => api.Services.GetRequiredService<FakeApiKeyVerifier>();

    // Well-formed and unique, so a test's script is consumed only by its own key.
    private static string NewKey() => $"sk-{LeakMarker}-{Guid.NewGuid():N}";

    [Fact]
    public async Task An_account_without_a_key_reads_not_configured_and_required()
    {
        using var caller = await api.CreateCallerAsync();

        var status = await GetStatusAsync(caller);

        Assert.False(status.Configured);
        Assert.True(status.Required);
        Assert.Null(status.Last4);
        Assert.Null(status.UpdatedAt);
    }

    [Fact]
    public async Task Save_read_replace_and_remove()
    {
        using var caller = await api.CreateCallerAsync();
        var first = NewKey();
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);

        // Surrounding whitespace is trimmed, so a pasted key with a trailing newline is still a key.
        using (var save = await caller.Client.PutAsJsonAsync(Path, new { apiKey = $"  {first}\n" }))
        {
            Assert.Equal(HttpStatusCode.NoContent, save.StatusCode);
        }

        Assert.Equal(1, Verifier.CallsFor(first));
        var saved = await GetStatusAsync(caller);
        Assert.True(saved.Configured);
        Assert.Equal(first[^4..], saved.Last4);
        Assert.NotNull(saved.UpdatedAt);
        Assert.True(saved.UpdatedAt >= before);

        var second = NewKey();
        using (var replace = await caller.Client.PutAsJsonAsync(Path, new { apiKey = second }))
        {
            Assert.Equal(HttpStatusCode.NoContent, replace.StatusCode);
        }

        Assert.Equal(second[^4..], (await GetStatusAsync(caller)).Last4);
        Assert.Equal(second, await PlaintextAsync(caller));

        using (var remove = await caller.Client.DeleteAsync(Path))
        {
            Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
        }

        var removed = await GetStatusAsync(caller);
        Assert.False(removed.Configured);
        Assert.Null(removed.Last4);
        Assert.Null(removed.UpdatedAt);

        // Removing a key the account no longer has is still a 204.
        using var again = await caller.Client.DeleteAsync(Path);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
    }

    [Fact]
    public async Task Another_account_neither_sees_nor_removes_the_key()
    {
        using var owner = await api.CreateCallerAsync();
        using var other = await api.CreateCallerAsync();
        var key = NewKey();
        using (var save = await owner.Client.PutAsJsonAsync(Path, new { apiKey = key }))
        {
            Assert.Equal(HttpStatusCode.NoContent, save.StatusCode);
        }

        Assert.False((await GetStatusAsync(other)).Configured);
        using (var remove = await other.Client.DeleteAsync(Path))
        {
            Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
        }

        Assert.Equal(key, await PlaintextAsync(owner));
    }

    public static TheoryData<string?> MalformedKeys => new()
    {
        null,
        "",
        "   ",
        "not-an-openai-key-0123456789",
        "sk-short",
        "sk-" + new string('a', 198),
        "sk-has a space-0123456789",
        "sk-has\ttab-0123456789abcdef",
        "SK-upper-case-prefix-0123456789",
    };

    [Theory]
    [MemberData(nameof(MalformedKeys))]
    public async Task A_malformed_key_is_400_on_the_field_without_a_check_or_a_save(string? apiKey)
    {
        using var caller = await api.CreateCallerAsync();

        using var response = await caller.Client.PutAsJsonAsync(Path, new { apiKey });

        await AssertFieldErrorAsync(response, expectedMessage: null);
        if (apiKey is not null)
        {
            Assert.Equal(0, Verifier.CallsFor(apiKey.Trim()));
        }
        Assert.False((await GetStatusAsync(caller)).Configured);
    }

    [Fact]
    public async Task A_missing_field_is_400_on_the_field()
    {
        using var caller = await api.CreateCallerAsync();

        using var response = await caller.Client.PutAsJsonAsync(Path, new { });

        await AssertFieldErrorAsync(response, "The apiKey field is required.");
    }

    [Fact]
    public async Task The_shortest_and_longest_well_formed_keys_are_accepted()
    {
        using var caller = await api.CreateCallerAsync();

        foreach (var key in new[] { "sk-" + new string('a', 17), "sk-" + new string('b', 197) })
        {
            using var response = await caller.Client.PutAsJsonAsync(Path, new { apiKey = key });
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }
    }

    [Fact]
    public async Task A_key_rejected_by_OpenAI_is_400_never_401_and_is_not_saved()
    {
        using var caller = await api.CreateCallerAsync();
        var key = NewKey();
        Verifier.Script(key, ApiKeyVerification.Rejected);

        using var response = await caller.Client.PutAsJsonAsync(Path, new { apiKey = key });

        await AssertFieldErrorAsync(response, "OpenAI rejected this key.");
        Assert.False((await GetStatusAsync(caller)).Configured);
    }

    [Fact]
    public async Task A_key_without_access_to_the_model_is_400_naming_the_model_and_is_not_saved()
    {
        using var caller = await api.CreateCallerAsync();
        var key = NewKey();
        Verifier.Script(key, ApiKeyVerification.NoModelAccess);

        using var response = await caller.Client.PutAsJsonAsync(Path, new { apiKey = key });

        // ApiFactory sets OpenAI:Model to "test-model".
        await AssertFieldErrorAsync(response, "This key has no access to model test-model.");
        Assert.False((await GetStatusAsync(caller)).Configured);
    }

    [Fact]
    public async Task OpenAI_unavailable_is_503_and_keeps_the_previous_key()
    {
        using var caller = await api.CreateCallerAsync();
        var previous = NewKey();
        using (var save = await caller.Client.PutAsJsonAsync(Path, new { apiKey = previous }))
        {
            Assert.Equal(HttpStatusCode.NoContent, save.StatusCode);
        }

        var key = NewKey();
        Verifier.Script(key, ApiKeyVerification.Unavailable);

        using var response = await caller.Client.PutAsJsonAsync(Path, new { apiKey = key });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(previous, await PlaintextAsync(caller));
    }

    // Lessons: a limit is proven with requests released together and exact counts. Every attempt counts, valid or not,
    // so the 11 rejected keys give 10 × 400 and 1 × 429; another account's limit is untouched.
    [Fact]
    public async Task The_eleventh_attempt_in_the_window_is_429_and_the_limit_is_per_account()
    {
        using var caller = await api.CreateCallerAsync();
        using var other = await api.CreateCallerAsync();
        var keys = Enumerable.Range(0, SettingsEndpoints.ApiKeyWritesPerWindow + 1).Select(_ => NewKey()).ToList();
        foreach (var key in keys)
        {
            Verifier.Script(key, ApiKeyVerification.Rejected);
        }

        var statuses = await SendTogetherAsync(caller, keys);

        var rejected = statuses.Count(s => s == HttpStatusCode.BadRequest);
        var limited = statuses.Count(s => s == HttpStatusCode.TooManyRequests);
        Assert.True(rejected == SettingsEndpoints.ApiKeyWritesPerWindow && limited == 1,
            $"Expected {SettingsEndpoints.ApiKeyWritesPerWindow} × 400 and 1 × 429, got {Histogram(statuses)}.");
        // The limited request never reached the check.
        Assert.Equal(SettingsEndpoints.ApiKeyWritesPerWindow, keys.Sum(Verifier.CallsFor));

        // Reads and removes are not limited.
        using (var read = await caller.Client.GetAsync(Path))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        }
        using (var remove = await caller.Client.DeleteAsync(Path))
        {
            Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
        }

        using var otherSave = await other.Client.PutAsJsonAsync(Path, new { apiKey = NewKey() });
        Assert.Equal(HttpStatusCode.NoContent, otherSave.StatusCode);
    }

    // The Development-only Sample generator calls no model, so the settings screen says a key is not required.
    [Fact]
    public async Task With_a_generator_that_needs_no_key_the_status_says_not_required()
    {
        await using var host = api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IQuestionGenerator>();
            services.AddSingleton<IQuestionGenerator, SampleQuestionGenerator>();
        }));
        using var caller = await api.CreateCallerAsync(host);

        var status = await GetStatusAsync(caller);

        Assert.False(status.Required);
        Assert.False(status.Configured);
    }

    // Every path a key takes: saved, replaced, rejected, without model access, unavailable, malformed, limited, removed.
    // No response body and no log line of any category carries the key.
    [Fact]
    public async Task The_key_appears_in_no_response_and_no_log_line()
    {
        var capture = new CapturingLoggerProvider();
        await using var host = api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<ILoggerProvider>(capture)));
        var verifier = host.Services.GetRequiredService<FakeApiKeyVerifier>();
        using var caller = await api.CreateCallerAsync(host);
        var bodies = new List<string>();

        async Task SendAsync(HttpMethod method, string? apiKey)
        {
            using var request = new HttpRequestMessage(method, Path)
            {
                Content = method == HttpMethod.Put ? JsonContent.Create(new { apiKey }) : null,
            };
            using var response = await caller.Client.SendAsync(request);
            bodies.Add(await response.Content.ReadAsStringAsync());
        }

        var rejected = NewKey();
        verifier.Script(rejected, ApiKeyVerification.Rejected);
        var noAccess = NewKey();
        verifier.Script(noAccess, ApiKeyVerification.NoModelAccess);
        var unavailable = NewKey();
        verifier.Script(unavailable, ApiKeyVerification.Unavailable);

        await SendAsync(HttpMethod.Put, NewKey());
        await SendAsync(HttpMethod.Get, null);
        await SendAsync(HttpMethod.Put, NewKey());
        await SendAsync(HttpMethod.Get, null);
        await SendAsync(HttpMethod.Put, rejected);
        await SendAsync(HttpMethod.Put, noAccess);
        await SendAsync(HttpMethod.Put, unavailable);
        await SendAsync(HttpMethod.Put, $"sk-{LeakMarker} with spaces 0123456789");
        // Six attempts so far; of the next six, the last two (the eleventh and twelfth) are over the limit.
        await SendAsync(HttpMethod.Put, NewKey());
        await SendAsync(HttpMethod.Put, NewKey());
        await SendAsync(HttpMethod.Put, NewKey());
        await SendAsync(HttpMethod.Put, NewKey());
        await SendAsync(HttpMethod.Put, NewKey());
        await SendAsync(HttpMethod.Put, NewKey());
        await SendAsync(HttpMethod.Get, null);
        await SendAsync(HttpMethod.Delete, null);

        Assert.All(bodies, body => Assert.DoesNotContain(LeakMarker, body, StringComparison.Ordinal));
        Assert.NotEmpty(capture.Entries);
        Assert.All(capture.Entries, entry =>
        {
            Assert.DoesNotContain(LeakMarker, entry.Message, StringComparison.Ordinal);
            Assert.All(entry.State, pair => Assert.DoesNotContain(LeakMarker, pair.Value?.ToString() ?? "", StringComparison.Ordinal));
            Assert.DoesNotContain(LeakMarker, entry.Exception?.ToString() ?? "", StringComparison.Ordinal);
        });
    }

    private async Task<ApiKeyStatusResponse> GetStatusAsync(Caller caller)
    {
        using var response = await caller.Client.GetAsync(Path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<ApiKeyStatusResponse>()
            ?? throw new InvalidOperationException("The status response was empty.");
    }

    // The stored key, decrypted as the generation processor would read it (the account's own scope).
    private async Task<string?> PlaintextAsync(Caller caller)
    {
        using var scope = api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<CurrentAccount>().Id = caller.AccountId;
        return await scope.ServiceProvider.GetRequiredService<AccountApiKeys>().GetPlaintextAsync(CancellationToken.None);
    }

    private static async Task AssertFieldErrorAsync(HttpResponseMessage response, string? expectedMessage)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        var messages = Assert.Contains("apiKey", problem.Errors);
        if (expectedMessage is not null)
        {
            Assert.Equal(expectedMessage, Assert.Single(messages));
        }
    }

    // Every request is built first and waits on one gate, so all of them reach the endpoint together.
    private static async Task<List<HttpStatusCode>> SendTogetherAsync(Caller caller, IEnumerable<string> keys)
    {
        var built = keys.Select(key => new HttpRequestMessage(HttpMethod.Put, Path) { Content = JsonContent.Create(new { apiKey = key }) })
            .ToList();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sends = built
            .Select(request => Task.Run(async () =>
            {
                await gate.Task;
                using (request)
                {
                    using var response = await caller.Client.SendAsync(request);
                    return response.StatusCode;
                }
            }))
            .ToList();

        gate.SetResult();
        return [.. await Task.WhenAll(sends)];
    }

    private static string Histogram(IEnumerable<HttpStatusCode> statuses) =>
        string.Join(", ", statuses.GroupBy(s => s).OrderBy(g => g.Key).Select(g => $"{(int)g.Key} × {g.Count()}"));

    private sealed record CapturedLog(string Message, IReadOnlyList<KeyValuePair<string, object?>> State, Exception? Exception);

    // Every category, the framework's included: the key must not reach any of them.
    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<CapturedLog> _entries = new();

        public IReadOnlyList<CapturedLog> Entries => _entries.ToList();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(_entries);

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
                entries.Enqueue(new CapturedLog(formatter(state, exception), values.ToList(), exception));
            }
        }
    }
}
