namespace rewise.Generation;

// Local stand-in for the model, needing no account key: every article gets the same fixed question set.
// Selected with Generation:Generator = "Sample" (appsettings.Development.json); Program.cs refuses it outside
// Development, so a deployed API never serves sample questions. The questions do not come from the article (FR-007).
public sealed class SampleQuestionGenerator : IQuestionGenerator
{
    // Long enough to see the Generating stage in the UI, short enough not to slow local work down.
    private static readonly TimeSpan SimulatedLatency = TimeSpan.FromSeconds(3);

    private static readonly IReadOnlyList<GeneratedQuestion> Questions =
    [
        new("Sample question 1: which option is marked as correct?",
            ["Option A (correct)", "Option B", "Option C", "Option D"], 0),
        new("Sample question 2: what does the sample generator return for every article?",
            ["A different set each time", "The same fixed set of questions", "No questions", "Questions from the article"], 1),
        new("Sample question 3: which configuration value selects the sample generator?",
            ["OpenAI:Model", "Articles:MaxTitleLength", "Generation:Generator = Sample", "ConnectionStrings:Rewise"], 2),
        new("Sample question 4: in which environment may the sample generator run?",
            ["Production", "Any environment", "Staging", "Development only"], 3),
        new("Sample question 5: what replaces the sample generator once a key is available?",
            ["The OpenAI generator", "Nothing", "A second sample generator", "Manual questions"], 0),
    ];

    // No model is called, so no key is needed.
    public bool RequiresApiKey => false;

    public async Task<IReadOnlyList<GeneratedQuestion>> GenerateAsync(string? apiKey, string title, string content, CancellationToken ct)
    {
        await Task.Delay(SimulatedLatency, ct);
        return Questions;
    }
}
