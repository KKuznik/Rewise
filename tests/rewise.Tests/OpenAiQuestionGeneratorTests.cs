using System.ClientModel.Primitives;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using rewise.Generation;
using Xunit;
using Xunit.Abstractions;

namespace rewise.Tests;

// The mapping from OpenAI's answers to a failure category (the S-02 rule: 429/5xx/timeout/network → Transient,
// unusable output → InvalidOutput, other 4xx → Permanent; since BYOK, 401/403 and an exhausted quota → ApiKeyRejected,
// because only another key of the account can help). The category decides whether a paid call is repeated, and the
// message is the only record of the cause, so both are checked behind a fake HTTP handler: no database, no real model
// call. The key is the article owner's, passed with each call; the handler checks it reaches the Authorization header.
[Trait("Category", "NoDocker")]
public sealed class OpenAiQuestionGeneratorTests(ITestOutputHelper output)
{
    private const string ApiKey = "sk-test-SECRET-key";
    private const string Title = "Title-LEAK-MARKER-7f3a";
    private const string Content = "Content-LEAK-MARKER-9c1e: the article text that must never reach a log or an error message.";

    [Fact]
    public async Task Rejected_request_is_permanent()
    {
        var handler = FakeHandler.Returning(() => ErrorResponse(HttpStatusCode.BadRequest));

        var ex = await AssertFailsAsync(handler, QuestionGenerationErrorCategory.Permanent);

        Assert.Equal(1, handler.RequestCount);
        Assert.Contains("400", ex.Message);
    }

    // The account's key is refused or lacks permission: only another key in Settings helps, so it is not retried.
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Rejected_key_is_api_key_rejected(HttpStatusCode status)
    {
        var handler = FakeHandler.Returning(() => ErrorResponse(status));

        var ex = await AssertFailsAsync(handler, QuestionGenerationErrorCategory.ApiKeyRejected);

        Assert.Equal(1, handler.RequestCount);
        Assert.Contains(((int)status).ToString(), ex.Message);
    }

    [Fact]
    public async Task The_key_of_each_call_is_the_one_sent_to_OpenAI()
    {
        const string json = """{"questions":[{"text":"Q?","options":["A","B","C","D"],"correctOptionIndex":0}]}""";
        var handler = FakeHandler.Returning(() => Completion(json));
        var generator = CreateGenerator(handler);

        await generator.GenerateAsync("sk-key-of-account-a", Title, Content, CancellationToken.None);
        await generator.GenerateAsync("sk-key-of-account-b", Title, Content, CancellationToken.None);

        // One singleton, no key of its own: each call carries its account's key and nothing else.
        Assert.Equal(["Bearer sk-key-of-account-a", "Bearer sk-key-of-account-b"], handler.Authorizations);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_call_without_a_key_is_a_programming_error_and_reaches_no_one(string? apiKey)
    {
        var handler = FakeHandler.Returning(() => Completion("{}"));
        var generator = CreateGenerator(handler);

        await Assert.ThrowsAsync<ArgumentException>(
            () => generator.GenerateAsync(apiKey, Title, Content, CancellationToken.None));

        Assert.Equal(0, handler.RequestCount);
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Rate_limit_and_server_errors_are_transient(HttpStatusCode status)
    {
        var handler = FakeHandler.Returning(() => ErrorResponse(status));

        await AssertFailsAsync(handler, QuestionGenerationErrorCategory.Transient);
    }

    // The client's own retries are off: the worker's bounded retry is the only one, so one failure is one paid call.
    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Retryable_status_is_not_retried_by_the_client(HttpStatusCode status)
    {
        var handler = FakeHandler.Returning(() => ErrorResponse(status));

        await AssertFailsAsync(handler, QuestionGenerationErrorCategory.Transient);

        Assert.Equal(1, handler.RequestCount);
    }

    // An exhausted quota answers 429 like a rate limit, but stays exhausted until the key's owner pays: not retried.
    [Fact]
    public async Task Exhausted_quota_is_api_key_rejected_and_named()
    {
        var handler = FakeHandler.Returning(
            () => ErrorResponse(HttpStatusCode.TooManyRequests, code: "insufficient_quota", type: "insufficient_quota"));

        var ex = await AssertFailsAsync(handler, QuestionGenerationErrorCategory.ApiKeyRejected);

        Assert.Equal(1, handler.RequestCount);
        Assert.Contains("insufficient_quota", ex.Message);
    }

    [Fact]
    public async Task Rate_limit_is_transient_and_named()
    {
        var handler = FakeHandler.Returning(
            () => ErrorResponse(HttpStatusCode.TooManyRequests, code: "rate_limit_exceeded", type: "requests"));

        var ex = await AssertFailsAsync(handler, QuestionGenerationErrorCategory.Transient);

        Assert.Equal("OpenAI returned status 429 (rate_limit_exceeded, requests).", ex.Message);
    }

    [Fact]
    public async Task Invalid_key_is_api_key_rejected_and_named()
    {
        var handler = FakeHandler.Returning(
            () => ErrorResponse(HttpStatusCode.Unauthorized, code: "invalid_api_key", type: "invalid_request_error"));

        var ex = await AssertFailsAsync(handler, QuestionGenerationErrorCategory.ApiKeyRejected);

        Assert.Equal("OpenAI returned status 401 (invalid_api_key, invalid_request_error).", ex.Message);
    }

    // The body may be empty, not JSON or shaped differently: the category then follows the status alone.
    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "", QuestionGenerationErrorCategory.Transient)]
    [InlineData(HttpStatusCode.TooManyRequests, "<html>Too Many Requests</html>", QuestionGenerationErrorCategory.Transient)]
    [InlineData(HttpStatusCode.Unauthorized, "not json at all", QuestionGenerationErrorCategory.ApiKeyRejected)]
    [InlineData(HttpStatusCode.Unauthorized, "[1,2,3]", QuestionGenerationErrorCategory.ApiKeyRejected)]
    [InlineData(HttpStatusCode.BadRequest, "not json at all", QuestionGenerationErrorCategory.Permanent)]
    [InlineData(HttpStatusCode.InternalServerError, """{"error":"plain string"}""", QuestionGenerationErrorCategory.Transient)]
    [InlineData(HttpStatusCode.InternalServerError, """{"error":{"code":42,"type":null}}""", QuestionGenerationErrorCategory.Transient)]
    public async Task Unreadable_error_body_falls_back_to_the_status(
        HttpStatusCode status, string body, QuestionGenerationErrorCategory expected)
    {
        var handler = FakeHandler.Returning(() => Json(status, body));

        var ex = await AssertFailsAsync(handler, expected);

        Assert.Equal($"OpenAI returned status {(int)status}.", ex.Message);
    }

    // OpenAI's own error text can quote a fragment of the key; it never reaches our message.
    [Fact]
    public async Task Provider_error_message_is_not_copied()
    {
        var handler = FakeHandler.Returning(() => ErrorResponse(
            HttpStatusCode.Unauthorized,
            code: "invalid_api_key",
            type: "invalid_request_error",
            message: $"Incorrect API key provided: {ApiKey}. LEAK-MARKER-provider"));

        var ex = await AssertFailsAsync(handler, QuestionGenerationErrorCategory.ApiKeyRejected);

        Assert.DoesNotContain("Incorrect API key", ex.Message);
    }

    // Only lower-case letters, digits, '_', '.' and '-', at most 64 characters; anything else is dropped whole.
    [Theory]
    [InlineData("insufficient quota")]
    [InlineData("Invalid_Api_Key")]
    [InlineData("code\nwith-newline")]
    [InlineData("insufficient_quota: Incorrect API key provided: sk-test-SECRET-key")]
    public async Task Code_outside_the_allow_list_is_dropped(string code)
    {
        var handler = FakeHandler.Returning(() => ErrorResponse(HttpStatusCode.TooManyRequests, code: code, type: "requests"));

        var ex = await AssertFailsAsync(handler, QuestionGenerationErrorCategory.Transient);

        Assert.Equal("OpenAI returned status 429 (requests).", ex.Message);
    }

    [Fact]
    public async Task Overlong_code_is_dropped()
    {
        var handler = FakeHandler.Returning(
            () => ErrorResponse(HttpStatusCode.Unauthorized, code: new string('a', 65), type: "invalid_request_error"));

        var ex = await AssertFailsAsync(handler, QuestionGenerationErrorCategory.ApiKeyRejected);

        Assert.Equal("OpenAI returned status 401 (invalid_request_error).", ex.Message);
    }

    [Fact]
    public async Task Network_failure_is_transient()
    {
        var handler = FakeHandler.Throwing(
            () => new HttpRequestException(HttpRequestError.NameResolutionError, "No such host: LEAK-MARKER.example."));

        var ex = await AssertFailsAsync(handler, QuestionGenerationErrorCategory.Transient);

        Assert.Equal(1, handler.RequestCount);
        Assert.Equal("OpenAI call failed (HttpRequestException, NameResolutionError).", ex.Message);
    }

    // The SDK reports its NetworkTimeout as an OperationCanceledException (a TaskCanceledException):
    // Transient, with the configured limit in the message.
    [Fact]
    public async Task Network_timeout_is_transient()
    {
        var handler = FakeHandler.Hanging();

        var ex = await AssertFailsAsync(handler, QuestionGenerationErrorCategory.Transient, timeoutSeconds: 1);

        output.WriteLine($"Timeout surfaced as {ex.InnerException?.GetType().FullName ?? "(no inner exception)"}.");
        Assert.Equal("OpenAI call timed out after 1 s.", ex.Message);
    }

    [Fact]
    public async Task Cancellation_by_the_caller_is_not_a_generation_failure()
    {
        var handler = FakeHandler.Hanging();
        var generator = CreateGenerator(handler);
        using var cts = new CancellationTokenSource();

        var call = generator.GenerateAsync(ApiKey, Title, Content, cts.Token);
        await handler.RequestStarted.WaitAsync(TimeSpan.FromSeconds(30));
        cts.Cancel();

        // ThrowsAnyAsync: TaskCanceledException is an OperationCanceledException, a QuestionGenerationException is not.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
    }

    [Fact]
    public async Task Output_cut_off_by_length_is_invalid_output()
    {
        var handler = FakeHandler.Returning(() => Completion("""{"questions":[{"text":"Wh""", finishReason: "length"));

        var ex = await AssertFailsAsync(handler, QuestionGenerationErrorCategory.InvalidOutput);
        Assert.Equal("OpenAI finished with Length.", ex.Message);
    }

    [Fact]
    public async Task Refusal_is_invalid_output()
    {
        var handler = FakeHandler.Returning(() => Completion(content: null, refusal: "I can't help with that."));

        var ex = await AssertFailsAsync(handler, QuestionGenerationErrorCategory.InvalidOutput);
        Assert.Equal("OpenAI refused the request.", ex.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json at all")]
    [InlineData("{}")]
    [InlineData("""{"questions":null}""")]
    public async Task Unusable_content_is_invalid_output(string content)
    {
        var handler = FakeHandler.Returning(() => Completion(content));

        await AssertFailsAsync(handler, QuestionGenerationErrorCategory.InvalidOutput);
    }

    [Fact]
    public async Task Valid_answer_becomes_the_questions_as_returned()
    {
        const string json = """
            {"questions":[
              {"text":"First?","options":["A1","B1","C1","D1"],"correctOptionIndex":2},
              {"text":"Second?","options":["A2","B2","C2","D2"],"correctOptionIndex":0}
            ]}
            """;
        var handler = FakeHandler.Returning(() => Completion(json));
        var generator = CreateGenerator(handler);

        var questions = await generator.GenerateAsync(ApiKey, Title, Content, CancellationToken.None);

        Assert.Collection(
            questions,
            q =>
            {
                Assert.Equal("First?", q.Text);
                Assert.Equal(new[] { "A1", "B1", "C1", "D1" }, q.Options);
                Assert.Equal(2, q.CorrectOptionIndex);
            },
            q =>
            {
                Assert.Equal("Second?", q.Text);
                Assert.Equal(new[] { "A2", "B2", "C2", "D2" }, q.Options);
                Assert.Equal(0, q.CorrectOptionIndex);
            });
        Assert.Equal(1, handler.RequestCount);
    }

    // Every failure path: the category matches, and the exception message (the only record of the cause; the processor
    // logs it) carries neither the article, its title nor the key.
    private static async Task<QuestionGenerationException> AssertFailsAsync(
        FakeHandler handler, QuestionGenerationErrorCategory expected, int timeoutSeconds = 120)
    {
        var generator = CreateGenerator(handler, timeoutSeconds);

        var ex = await Assert.ThrowsAsync<QuestionGenerationException>(
            () => generator.GenerateAsync(ApiKey, Title, Content, CancellationToken.None));

        Assert.Equal(expected, ex.Category);
        Assert.DoesNotContain(Title, ex.Message);
        Assert.DoesNotContain("LEAK-MARKER", ex.Message);
        Assert.DoesNotContain(ApiKey, ex.Message);

        return ex;
    }

    private static OpenAiQuestionGenerator CreateGenerator(FakeHandler handler, int timeoutSeconds = 120) =>
        new(
            Options.Create(new OpenAiOptions { Model = "test-model", TimeoutSeconds = timeoutSeconds }),
            Options.Create(new GenerationOptions()),
            new HttpClientPipelineTransport(new HttpClient(handler)));

    // OpenAI's error body; code and type stay null unless a test names them.
    private static HttpResponseMessage ErrorResponse(
        HttpStatusCode status, string? code = null, string? type = null, string message = "Fake failure.") =>
        Json(status, JsonSerializer.Serialize(new { error = new { message, type, param = (string?)null, code } }));

    // The minimal Chat Completions response the SDK parses.
    private static HttpResponseMessage Completion(string? content, string finishReason = "stop", string? refusal = null)
    {
        var body = JsonSerializer.Serialize(new
        {
            id = "x",
            @object = "chat.completion",
            created = 0,
            model = "test-model",
            choices = new[]
            {
                new
                {
                    index = 0,
                    finish_reason = finishReason,
                    message = new { role = "assistant", content, refusal },
                },
            },
        });
        return Json(HttpStatusCode.OK, body);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    // Counts requests and records their Authorization headers; per test it answers, throws, or waits until its
    // request is cancelled.
    private sealed class FakeHandler(Func<CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        private readonly TaskCompletionSource _requestStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ConcurrentQueue<string?> _authorizations = new();
        private int _requestCount;

        public int RequestCount => Volatile.Read(ref _requestCount);

        public IReadOnlyList<string?> Authorizations => _authorizations.ToArray();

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
            Interlocked.Increment(ref _requestCount);
            _authorizations.Enqueue(request.Headers.Authorization?.ToString());
            _requestStarted.TrySetResult();
            return respond(cancellationToken);
        }
    }
}
