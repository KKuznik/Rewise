using System.ClientModel;
using System.ClientModel.Primitives;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAI.Models;
using rewise.Generation;

namespace rewise.Settings;

// Checks a key with GET /v1/models/{OpenAI:Model}: free, and it answers both "is the key valid" and "may it use the
// model the generator calls". One request per check: the client's own retries are off and the timeout is short,
// because the user waits for it on the settings screen.
// The key is never logged, and neither is anything from the provider's error body (its message can quote the key)
// nor an exception (a console formatter prints every inner message): only the outcome, the status and a type name.
public sealed class OpenAiApiKeyVerifier : IApiKeyVerifier
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private readonly string _model;
    private readonly TimeSpan _timeout;
    private readonly PipelineTransport? _transport;
    private readonly ILogger<OpenAiApiKeyVerifier> _logger;

    // The only constructor DI can see: the SDK's default HTTP transport.
    public OpenAiApiKeyVerifier(IOptions<OpenAiOptions> openAi, ILogger<OpenAiApiKeyVerifier> logger)
        : this(openAi, logger, transport: null, DefaultTimeout)
    {
    }

    // For tests only (a fake HTTP handler behind the transport); internal, so nothing registered in DI can reach it.
    internal OpenAiApiKeyVerifier(
        IOptions<OpenAiOptions> openAi,
        ILogger<OpenAiApiKeyVerifier> logger,
        PipelineTransport? transport,
        TimeSpan timeout)
    {
        // Program.cs validates the model at startup in every generator mode; this only narrows the nullable type.
        var model = openAi.Value.Model;
        if (string.IsNullOrWhiteSpace(model))
        {
            throw new InvalidOperationException("OpenAI:Model must be set.");
        }

        _model = model;
        _timeout = timeout;
        _transport = transport;
        _logger = logger;
    }

    public async Task<ApiKeyVerification> VerifyAsync(string apiKey, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);

        var options = new OpenAIClientOptions
        {
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
            NetworkTimeout = _timeout,
        };
        if (_transport is not null)
        {
            options.Transport = _transport;
        }

        // A client per check: the key belongs to the caller, never to this singleton.
        var client = new OpenAIModelClient(new ApiKeyCredential(apiKey), options);
        try
        {
            await client.GetModelAsync(_model, ct);
            return ApiKeyVerification.Valid;
        }
        catch (ClientResultException ex) when (ex.Status != 0)
        {
            var outcome = ex.Status switch
            {
                401 => ApiKeyVerification.Rejected,
                403 or 404 => ApiKeyVerification.NoModelAccess,
                // 408, 429, 5xx, and anything else that says nothing about the key.
                _ => ApiKeyVerification.Unavailable,
            };
            _logger.LogInformation("OpenAI key check: {Outcome} (status {Status}).", outcome, ex.Status);
            return outcome;
        }
        catch (ClientResultException ex)
        {
            // Status 0: no response at all; the transport wrapped the network failure.
            return Unavailable(ex.InnerException ?? ex);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            // Not the caller's cancellation: the client's NetworkTimeout fired.
            _logger.LogWarning("OpenAI key check: {Outcome} (timed out after {TimeoutSeconds} s, {ExceptionType}).",
                ApiKeyVerification.Unavailable, _timeout.TotalSeconds, ex.GetType().Name);
            return ApiKeyVerification.Unavailable;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            return Unavailable(ex);
        }
    }

    // Type names only: the exception's own message may carry a host name or a proxy address.
    private ApiKeyVerification Unavailable(Exception ex)
    {
        _logger.LogWarning("OpenAI key check: {Outcome} (call failed, {ExceptionType}).",
            ApiKeyVerification.Unavailable, ex.GetType().Name);
        return ApiKeyVerification.Unavailable;
    }
}
