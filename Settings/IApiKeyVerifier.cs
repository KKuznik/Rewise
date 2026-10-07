namespace rewise.Settings;

// Checks an account's model key with the provider before it is saved, so a typo or a key without access to the
// configured model shows up on the settings screen, not later as a Failed article.
public interface IApiKeyVerifier
{
    Task<ApiKeyVerification> VerifyAsync(string apiKey, CancellationToken ct);
}

public enum ApiKeyVerification
{
    // The provider accepted the key and it can use the configured model.
    Valid,

    // The provider does not accept the key (401).
    Rejected,

    // The key is accepted, but the configured model is not available to it (403, 404).
    NoModelAccess,

    // The provider could not answer the question (network, timeout, 429, 5xx): nothing is known about the key.
    Unavailable,
}
