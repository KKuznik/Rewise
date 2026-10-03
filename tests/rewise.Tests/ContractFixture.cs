using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace rewise.Tests;

// The frontend↔API contract: a response must equal its committed fixture in web/src/testing/contract/, which the
// frontend specs read. With UPDATE_CONTRACT_FIXTURES=1 the response is written as the new fixture instead.
// Compared parsed, not byte for byte: with core.autocrlf=true a checked-out fixture may have CRLF line endings.
public static class ContractFixture
{
    private const string UpdateVariable = "UPDATE_CONTRACT_FIXTURES";

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        // Readable dates ("+00:00", not "\u002B00:00"); the file is test data, never served as HTML.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static string Hint =>
        $"If the API change is intended, regenerate with {UpdateVariable}=1 dotnet test rewise.sln --filter ContractFixtureTests " +
        "and commit the fixtures.";

    public static async Task AssertMatchesAsync(string fileName, HttpResponseMessage response, HttpStatusCode expectedStatus)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expectedStatus,
            $"{fileName}: expected {(int)expectedStatus}, got {(int)response.StatusCode}.\n{body}");

        var actual = JsonNode.Parse(body) ?? throw new InvalidOperationException($"{fileName}: the response body is JSON null.");
        // ProblemDetails may carry the request's traceId, which is random per request; it is the only field dropped.
        if (actual is JsonObject problem && problem.ContainsKey("traceId"))
        {
            problem.Remove("traceId");
        }

        var path = Path.Combine(RepositoryPaths.ContractFixtures, fileName);
        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            Directory.CreateDirectory(RepositoryPaths.ContractFixtures);
            await File.WriteAllTextAsync(path, Serialize(actual) + "\n");
            return;
        }

        Assert.True(File.Exists(path), $"{fileName}: no fixture at {path}. {Hint}");
        var expected = JsonNode.Parse(await File.ReadAllTextAsync(path));
        Assert.True(JsonNode.DeepEquals(expected, actual),
            $"{fileName}: the response no longer matches the fixture.\n" +
            $"Expected:\n{(expected is null ? "null" : Serialize(expected))}\n" +
            $"Actual:\n{Serialize(actual)}\n" +
            Hint);
    }

    // Utf8JsonWriter indents with Environment.NewLine on .NET 8 (no NewLine option), so normalize to "\n".
    private static string Serialize(JsonNode node) => node.ToJsonString(WriteOptions).Replace("\r\n", "\n");
}
