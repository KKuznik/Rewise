using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using rewise.Generation;
using rewise.Settings;

namespace rewise.Api;

// Required: whether generation needs the account's own key (false with the Development-only Sample generator).
// Last4 is the only part of the key that ever leaves the server.
public sealed record ApiKeyStatusResponse(bool Configured, bool Required, string? Last4, DateTimeOffset? UpdatedAt);

// Nullable on purpose: a missing field reaches the handler and becomes a 400, not a JSON binding failure.
public sealed record SaveApiKeyRequest(string? ApiKey);

// The account's own OpenAI key (BYOK): its status, a replace after a check with OpenAI, and a remove.
// Everything goes through AccountApiKeys, under the FR-003 barrier; the full key is never returned, logged or echoed.
public static class SettingsEndpoints
{
    // The rate-limiter policy on PUT (Program.cs): with open registration the check would otherwise be a free tester
    // of stolen keys, so each account gets a few attempts per window, valid or not. Every attempt counts on purpose,
    // a 400, 409 or 503 included: each one may call OpenAI, so a user retrying through an OpenAI outage can use up
    // the window without any key being judged.
    public const string ApiKeyWritePolicy = "api-key-write";
    public const int ApiKeyWritesPerWindow = 10;
    public static readonly TimeSpan ApiKeyWriteWindow = TimeSpan.FromHours(1);

    private const string KeyPrefix = "sk-";
    private const int MinKeyLength = 20;
    private const int MaxKeyLength = 200;

    public static RouteGroupBuilder MapSettingsEndpoints(this RouteGroupBuilder api)
    {
        var settings = api.MapGroup("/settings");

        settings.MapGet("/api-key", GetApiKeyAsync);
        settings.MapPut("/api-key", SaveApiKeyAsync).RequireRateLimiting(ApiKeyWritePolicy);
        settings.MapDelete("/api-key", RemoveApiKeyAsync);

        return api;
    }

    private static async Task<Ok<ApiKeyStatusResponse>> GetApiKeyAsync(
        AccountApiKeys keys, IQuestionGenerator generator, CancellationToken cancellationToken)
    {
        var status = await keys.GetStatusAsync(cancellationToken);
        return TypedResults.Ok(new ApiKeyStatusResponse(status.Configured, generator.RequiresApiKey, status.Last4, status.UpdatedAt));
    }

    // A rejected key is a 400 on the field, never a 401: the frontend treats every 401 as an expired session.
    private static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> SaveApiKeyAsync(
        SaveApiKeyRequest request,
        AccountApiKeys keys,
        IApiKeyVerifier verifier,
        IOptions<OpenAiOptions> openAi,
        CancellationToken cancellationToken)
    {
        // The format first: a key that cannot be one never reaches OpenAI.
        var apiKey = request.ApiKey?.Trim() ?? string.Empty;
        if (apiKey.Length == 0)
        {
            return KeyError("The apiKey field is required.");
        }

        if (!apiKey.StartsWith(KeyPrefix, StringComparison.Ordinal)
            || apiKey.Length < MinKeyLength
            || apiKey.Length > MaxKeyLength
            || apiKey.Any(char.IsWhiteSpace))
        {
            return KeyError(
                $"An OpenAI API key starts with \"{KeyPrefix}\", has {MinKeyLength} to {MaxKeyLength} characters and no spaces.");
        }

        switch (await verifier.VerifyAsync(apiKey, cancellationToken))
        {
            case ApiKeyVerification.Valid:
                break;
            case ApiKeyVerification.Rejected:
                return KeyError("OpenAI rejected this key.");
            case ApiKeyVerification.NoModelAccess:
                return KeyError($"This key has no access to model {openAi.Value.Model}.");
            default:
                // Nothing is known about the key, so it is not saved; the previous one (if any) stays.
                return TypedResults.Problem(
                    detail: "Could not reach OpenAI to check the key. Try again.",
                    statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        if (await keys.SaveAsync(apiKey, cancellationToken) == AccountApiKeySaveResult.Conflict)
        {
            return TypedResults.Problem(
                detail: "The key was changed by another request at the same time; reload and try again.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return TypedResults.NoContent();
    }

    // The end state is "no key", so removing a key the account does not have is a 204 too.
    private static async Task<NoContent> RemoveApiKeyAsync(AccountApiKeys keys, CancellationToken cancellationToken)
    {
        await keys.RemoveAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    // Never echoes the submitted value.
    private static ValidationProblem KeyError(string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["apiKey"] = [message] });
}
