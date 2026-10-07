using System.ClientModel.Primitives;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using rewise.Generation;
using rewise.Settings;
using Xunit;

namespace rewise.Tests;

// The mapping from OpenAI's answer to GET /v1/models/{model} to a key check outcome (401 → Rejected, 403/404 →
// NoModelAccess, network/timeout/429/5xx → Unavailable), behind a fake HTTP handler: no database, no real call.
// Every path also checks that the key reaches only the Authorization header, never a log line.
[Trait("Category", "NoDocker")]
public sealed class OpenAiApiKeyVerifierTests
{
    private const string ApiKey = "sk-test-LEAK-MARKER-key-0123456789";
    private const string Model = "test-model";

    [Fact]
    public async Task Ok_is_valid_and_asks_for_the_configured_model_with_the_key()
    {
        var handler = FakeHandler.Returning(() => Json(HttpStatusCode.OK,
            """{"id":"test-model","object":"model","created":0,"owned_by":"openai"}"""));

        var outcome = await VerifyAsync(handler);

        Assert.Equal(ApiKeyVerification.Valid, outcome);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.EndsWith($"/models/{Model}", request.Path, StringComparison.Ordinal);
        Assert.Equal($"Bearer {ApiKey}", request.Authorization);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, ApiKeyVerification.Rejected)]
    [InlineData(HttpStatusCode.Forbidden, ApiKeyVerification.NoModelAccess)]
    [InlineData(HttpStatusCode.NotFound, ApiKeyVerification.NoModelAccess)]
    [InlineData(HttpStatusCode.TooManyRequests, ApiKeyVerification.Unavailable)]
    [InlineData(HttpStatusCode.InternalServerError, ApiKeyVerification.Unavailable)]
    [InlineData(HttpStatusCode.ServiceUnavailable, ApiKeyVerification.Unavailable)]
    public async Task Status_maps_to_the_outcome_with_one_request(HttpStatusCode status, ApiKeyVerification expected)
    {
        // OpenAI's own error text can quote the key; it must not reach a log line.
        var handler = FakeHandler.Returning(() => ErrorResponse(status, $"Incorrect API key provided: {ApiKey}."));

        var outcome = await VerifyAsync(handler);

        Assert.Equal(expected, outcome);
        // The client's own retries are off: one check is one request.
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Network_failure_is_unavailable()
    {
        var handler = FakeHandler.Throwing(
            () => new HttpRequestException(HttpRequestError.NameResolutionError, $"No such host for {ApiKey}."));

        Assert.Equal(ApiKeyVerification.Unavailable, await VerifyAsync(handler));
    }

    [Fact]
    public async Task Timeout_is_unavailable()
    {
        var handler = FakeHandler.Hanging();

        Assert.Equal(ApiKeyVerification.Unavailable, await VerifyAsync(handler, TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task Cancellation_by_the_caller_is_not_an_outcome()
    {
        var handler = FakeHandler.Hanging();
        var verifier = CreateVerifier(handler, new CapturingLogger(), OpenAiApiKeyVerifier.DefaultTimeout);
        using var cts = new CancellationTokenSource();

        var call = verifier.VerifyAsync(ApiKey, cts.Token);
        await handler.RequestStarted.WaitAsync(TimeSpan.FromSeconds(30));
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
    }

    // Every path: the outcome is returned, and no log line or logged value carries the key or any exception.
    private static async Task<ApiKeyVerification> VerifyAsync(FakeHandler handler, TimeSpan? timeout = null)
    {
        var logger = new CapturingLogger();
        var verifier = CreateVerifier(handler, logger, timeout ?? OpenAiApiKeyVerifier.DefaultTimeout);

        var outcome = await verifier.VerifyAsync(ApiKey, CancellationToken.None);

        Assert.All(logger.Entries, entry =>
        {
            Assert.DoesNotContain("LEAK-MARKER", entry.Message);
            Assert.All(entry.State, pair => Assert.DoesNotContain("LEAK-MARKER", pair.Value?.ToString() ?? ""));
            // A console formatter prints a passed exception with every inner message, so none is passed at all.
            Assert.Null(entry.Exception);
        });
        if (outcome != ApiKeyVerification.Valid)
        {
            Assert.Contains(logger.Entries, entry => entry.Message.Contains(outcome.ToString(), StringComparison.Ordinal));
        }

        return outcome;
    }

    private static OpenAiApiKeyVerifier CreateVerifier(FakeHandler handler, CapturingLogger logger, TimeSpan timeout) =>
        new(
            Options.Create(new OpenAiOptions { Model = Model }),
            logger,
            new HttpClientPipelineTransport(new HttpClient(handler)),
            timeout);

    private static HttpResponseMessage ErrorResponse(HttpStatusCode status, string message) =>
        Json(status, JsonSerializer.Serialize(new
        {
            error = new { message, type = "invalid_request_error", param = (string?)null, code = "invalid_api_key" },
        }));

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed record SeenRequest(HttpMethod Method, string Path, string? Authorization);

    // Records each request; per test it answers, throws, or waits until its request is cancelled.
    private sealed class FakeHandler(Func<CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        private readonly ConcurrentQueue<SeenRequest> _requests = new();
        private readonly TaskCompletionSource _requestStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<SeenRequest> Requests => _requests.ToList();

        public Task RequestStarted => _requestStarted.Task;

        public static FakeHandler Returning(Func<HttpResponseMessage> response) => new(_ => Task.FromResult(response()));

        public static FakeHandler Throwing(Func<Exception> exception) => new(_ => Task.FromException<HttpResponseMessage>(exception()));

        public static FakeHandler Hanging() => new(async ct =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("Unreachable: the delay only ends by cancellation.");
        });

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _requests.Enqueue(new SeenRequest(
                request.Method, request.RequestUri?.AbsolutePath ?? "", request.Headers.Authorization?.ToString()));
            _requestStarted.TrySetResult();
            return respond(cancellationToken);
        }
    }

    private sealed record CapturedLog(string Message, IReadOnlyList<KeyValuePair<string, object?>> State, Exception? Exception);

    private sealed class CapturingLogger : ILogger<OpenAiApiKeyVerifier>
    {
        private readonly ConcurrentQueue<CapturedLog> _entries = new();

        public IReadOnlyList<CapturedLog> Entries => _entries.ToList();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var values = state as IReadOnlyList<KeyValuePair<string, object?>> ?? [];
            _entries.Enqueue(new CapturedLog(formatter(state, exception), values.ToList(), exception));
        }
    }
}
