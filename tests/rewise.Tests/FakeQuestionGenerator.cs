using System.Collections.Concurrent;
using rewise.Generation;

namespace rewise.Tests;

// Stands in for OpenAI in every test (ApiFactory). Outcomes are scripted per article title, so a test's script
// is consumed only by its own article even when other articles share the queue; an unscripted call succeeds.
public sealed class FakeQuestionGenerator : IQuestionGenerator
{
    private readonly ConcurrentDictionary<string, ConcurrentQueue<Func<IReadOnlyList<GeneratedQuestion>>>> _scripts = new();
    private readonly ConcurrentDictionary<string, int> _calls = new();

    // The next calls for this title, in order; once used up, calls fall back to success.
    public void Script(string title, params Func<IReadOnlyList<GeneratedQuestion>>[] outcomes)
    {
        var queue = _scripts.GetOrAdd(title, _ => new ConcurrentQueue<Func<IReadOnlyList<GeneratedQuestion>>>());
        foreach (var outcome in outcomes)
        {
            queue.Enqueue(outcome);
        }
    }

    public int CallsFor(string title) => _calls.TryGetValue(title, out var count) ? count : 0;

    public Task<IReadOnlyList<GeneratedQuestion>> GenerateAsync(string title, string content, CancellationToken ct)
    {
        _calls.AddOrUpdate(title, 1, (_, count) => count + 1);

        var outcome = _scripts.TryGetValue(title, out var queue) && queue.TryDequeue(out var next) ? next : Succeed();
        return Task.FromResult(outcome());
    }

    public static Func<IReadOnlyList<GeneratedQuestion>> Succeed(int count = 5) => () => ValidSet(count);

    public static Func<IReadOnlyList<GeneratedQuestion>> Fail(QuestionGenerationErrorCategory category) =>
        () => throw new QuestionGenerationException(category, $"Scripted {category} failure.");

    public static Func<IReadOnlyList<GeneratedQuestion>> Return(IReadOnlyList<GeneratedQuestion> questions) => () => questions;

    // A set that passes QuestionSetValidator: distinct options, the correct one always "Right n".
    public static IReadOnlyList<GeneratedQuestion> ValidSet(int count) =>
        Enumerable.Range(1, count)
            .Select(n => new GeneratedQuestion($"Question {n}?", [$"Right {n}", $"Wrong {n}a", $"Wrong {n}b", $"Wrong {n}c"], 0))
            .ToList();
}
