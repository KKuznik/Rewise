using System.Collections.Concurrent;
using rewise.Settings;

namespace rewise.Tests;

// Stands in for the OpenAI key check in every test (ApiFactory). Outcomes are scripted per key, so tests sharing
// the host never consume each other's script; an unscripted key is Valid.
public sealed class FakeApiKeyVerifier : IApiKeyVerifier
{
    private readonly ConcurrentDictionary<string, ApiKeyVerification> _outcomes = new();
    private readonly ConcurrentDictionary<string, int> _calls = new();

    public void Script(string apiKey, ApiKeyVerification outcome) => _outcomes[apiKey] = outcome;

    public int CallsFor(string apiKey) => _calls.TryGetValue(apiKey, out var count) ? count : 0;

    public Task<ApiKeyVerification> VerifyAsync(string apiKey, CancellationToken ct)
    {
        _calls.AddOrUpdate(apiKey, 1, (_, count) => count + 1);
        return Task.FromResult(_outcomes.TryGetValue(apiKey, out var outcome) ? outcome : ApiKeyVerification.Valid);
    }
}
