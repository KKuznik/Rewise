using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using rewise.Generation;
using Xunit;
using Xunit.Abstractions;

namespace rewise.Tests;

// The mapping from OpenAI's answers to a failure category (the S-02 rule: 429/5xx/timeout/network → Transient,
// unusable output → InvalidOutput, 400/401/403 → Permanent). The category decides whether a paid call is repeated,
// so it is checked behind a fake HTTP handler: no database, no real model call.
[Trait("Category", "NoDocker")]
public sealed class OpenAiQuestionGeneratorTests(ITestOutputHelper output)
{
    private const string ApiKey = "sk-test-SECRET-key";
    private const string Title = "Title-LEAK-MARKER-7f3a";
    private const string Content = "Content-LEAK-MARKER-9c1e: the article text that must never reach a log or an error message.";

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Rejected_request_is_permanent(HttpStatusCode status)
    {
        var handler = FakeHandler.Returning(() => ErrorResponse(status));

        var ex = await AssertFailsAsync(handler, QuestionGenerationErrorCategory.Permanent);

        Assert.Equal(1, handler.RequestCount);
        Assert.Contains(((int)status).ToString(), ex.Message);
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

    [Fact]
    public async Task Network_failure_is_transient()
    {
        var handler = FakeHandler.Throwing(() => new HttpRequestException("Connection refused."));

        await AssertFailsAsync(handler, QuestionGenerationErrorCategory.Transient);

        Assert.Equal(1, handler.RequestCount);
    }

    // The SDK may report its NetworkTimeout as an OperationCanceledException or as a ClientResultException
    // with status 0; both are Transient, so only the category is checked.
    [Fact]
    public async Task Network_timeout_is_transient()
    {
        var handler = FakeHandler.Hanging();

        var ex = await AssertFailsAsync(handler, QuestionGenerationErrorCategory.Transient, timeoutSeconds: 1);

        output.WriteLine($"Timeout surfaced as {ex.InnerException?.GetType().FullName ?? "(no inner exception)"}.");
    }

    [Fact]
    public async Task Cancellation_by_the_caller_is_not_a_generation_failure()
    {
        var handler = FakeHandler.Hanging();
        var generator = CreateGenerator(handler, new CollectingLogger());
        using var cts = new CancellationTokenSource();

        var call = generator.GenerateAsync(Title, Content, cts.Token);
        await handler.RequestStarted.WaitAsync(TimeSpan.FromSeconds(30));
        cts.Cancel();

        // ThrowsAnyAsync: TaskCanceledException is an OperationCanceledException, a QuestionGenerationException is not.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
    }

    [Fact]
    public async Task Output_cut_off_by_length_is_invalid_output()
    {
        var handler = FakeHandler.Returning(() => Completion("""{"questions":[{"text":"Wh""", finishReason: "length"));

        await AssertFailsAsync(handler, QuestionGenerationErrorCategory.InvalidOutput);
    }

    [Fact]
    public async Task Refusal_is_invalid_output()
    {
        var handler = FakeHandler.Returning(() => Completion(content: null, refusal: "I can't help with that."));

        await AssertFailsAsync(handler, QuestionGenerationErrorCategory.InvalidOutput);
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
        var generator = CreateGenerator(handler, new CollectingLogger());

        var questions = await generator.GenerateAsync(Title, Content, CancellationToken.None);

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

    // Every failure path: the category matches, and neither the log nor the exception message carries
    // the article, its title or the key.
    private async Task<QuestionGenerationException> AssertFailsAsync(
        FakeHandler handler, QuestionGenerationErrorCategory expected, int timeoutSeconds = 120)
    {
        var logger = new CollectingLogger();
        var generator = CreateGenerator(handler, logger, timeoutSeconds);

        var ex = await Assert.ThrowsAsync<QuestionGenerationException>(
            () => generator.GenerateAsync(Title, Content, CancellationToken.None));

        Assert.Equal(expected, ex.Category);
        foreach (var text in logger.Messages.Append(ex.Message))
        {
            Assert.DoesNotContain(Title, text);
            Assert.DoesNotContain("LEAK-MARKER", text);
            Assert.DoesNotContain(ApiKey, text);
        }

        return ex;
    }

    private static OpenAiQuestionGenerator CreateGenerator(FakeHandler handler, CollectingLogger logger, int timeoutSeconds = 120) =>
        new(
            Options.Create(new OpenAiOptions { ApiKey = ApiKey, Model = "test-model", TimeoutSeconds = timeoutSeconds }),
            Options.Create(new GenerationOptions()),
            logger,
            new HttpClientPipelineTransport(new HttpClient(handler)));

    private static HttpResponseMessage ErrorResponse(HttpStatusCode status) =>
        Json(status, """{"error":{"message":"Fake failure.","type":"test_error","param":null,"code":null}}""");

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

    // Counts requests; per test it answers, throws, or waits until its request is cancelled.
    private sealed class FakeHandler(Func<CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        private readonly TaskCompletionSource _requestStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _requestCount;

        public int RequestCount => Volatile.Read(ref _requestCount);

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
            _requestStarted.TrySetResult();
            return respond(cancellationToken);
        }
    }

    // Keeps every formatted message and the message of any exception passed along with it.
    private sealed class CollectingLogger : ILogger<OpenAiQuestionGenerator>
    {
        private readonly List<string> _messages = [];

        public IReadOnlyList<string> Messages
        {
            get
            {
                lock (_messages)
                {
                    return _messages.ToList();
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_messages)
            {
                _messages.Add(formatter(state, exception));
                for (var inner = exception; inner is not null; inner = inner.InnerException)
                {
                    _messages.Add(inner.Message);
                }
            }
        }
    }
}
