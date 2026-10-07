using System.Collections.Concurrent;
using rewise.Generation;

namespace rewise.Tests;

// Stands in for OpenAI in every test (ApiFactory). Outcomes are scripted per article title, so a test's script
// is consumed only by its own article even when other articles share the queue; an unscripted call succeeds.
public sealed class FakeQuestionGenerator : IQuestionGenerator
{
    private readonly ConcurrentDictionary<string, ConcurrentQueue<Func<CancellationToken, Task<IReadOnlyList<GeneratedQuestion>>>>> _scripts = new();
    private readonly ConcurrentDictionary<string, int> _calls = new();
    private readonly ConcurrentDictionary<string, ConcurrentQueue<string?>> _keys = new();

    // The next calls for this title, in order; once used up, calls fall back to success.
    // Each outcome runs when the generator is called, not when it is scripted.
    public void Script(string title, params Func<IReadOnlyList<GeneratedQuestion>>[] outcomes) =>
        ScriptAsync(title, outcomes.Select(Wrap).ToArray());

    // Same as Script, for outcomes that wait, observe the token or fault asynchronously.
    public void ScriptAsync(string title, params Func<CancellationToken, Task<IReadOnlyList<GeneratedQuestion>>>[] outcomes)
    {
        var queue = _scripts.GetOrAdd(title, _ => new ConcurrentQueue<Func<CancellationToken, Task<IReadOnlyList<GeneratedQuestion>>>>());
        foreach (var outcome in outcomes)
        {
            queue.Enqueue(outcome);
        }
    }

    // Stands in for OpenAI, so it needs a key unless a test says otherwise.
    public bool RequiresApiKey { get; set; } = true;

    public int CallsFor(string title) => _calls.TryGetValue(title, out var count) ? count : 0;

    // The key of each call for this title, in call order: proves the model is called with the article owner's key.
    public IReadOnlyList<string?> KeysFor(string title) =>
        _keys.TryGetValue(title, out var keys) ? keys.ToArray() : [];

    public Task<IReadOnlyList<GeneratedQuestion>> GenerateAsync(string? apiKey, string title, string content, CancellationToken ct)
    {
        // As the real generator: the processor must have checked the key before calling.
        if (RequiresApiKey && string.IsNullOrWhiteSpace(apiKey))
        {
            throw new ArgumentException("The fake generator was called without an API key.", nameof(apiKey));
        }

        _calls.AddOrUpdate(title, 1, (_, count) => count + 1);
        _keys.GetOrAdd(title, _ => new ConcurrentQueue<string?>()).Enqueue(apiKey);

        var outcome = _scripts.TryGetValue(title, out var queue) && queue.TryDequeue(out var next) ? next : Wrap(Succeed());
        return outcome(ct);
    }

    public static Func<IReadOnlyList<GeneratedQuestion>> Succeed(int count = 5) => () => ValidSet(count);

    public static Func<IReadOnlyList<GeneratedQuestion>> Fail(QuestionGenerationErrorCategory category) =>
        () => throw new QuestionGenerationException(category, $"Scripted {category} failure.");

    public static Func<IReadOnlyList<GeneratedQuestion>> Return(IReadOnlyList<GeneratedQuestion> questions) => () => questions;

    // Any exception, including ones outside the generation domain (e.g. a bug in a real generator).
    public static Func<CancellationToken, Task<IReadOnlyList<GeneratedQuestion>>> Throw(Exception exception) =>
        _ => Task.FromException<IReadOnlyList<GeneratedQuestion>>(exception);

    // Never returns on its own: waits for the token, then throws OperationCanceledException carrying it.
    public static Func<CancellationToken, Task<IReadOnlyList<GeneratedQuestion>>> HangUntilCancelled() =>
        async ct =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("Task.Delay(Infinite) returned without cancellation.");
        };

    // A call that blocks until the test releases it; see GenerationGate.
    public static GenerationGate Gate() => new();

    // A set that passes QuestionSetValidator: distinct options, the correct one always "Right n".
    public static IReadOnlyList<GeneratedQuestion> ValidSet(int count) =>
        Enumerable.Range(1, count)
            .Select(n => new GeneratedQuestion($"Question {n}?", [$"Right {n}", $"Wrong {n}a", $"Wrong {n}b", $"Wrong {n}c"], 0))
            .ToList();

    // Running the sync outcome inside the delegate keeps its side effects at call time; a synchronous throw
    // surfaces from GenerateAsync as before, which the awaiting processor treats like a faulted task.
    private static Func<CancellationToken, Task<IReadOnlyList<GeneratedQuestion>>> Wrap(Func<IReadOnlyList<GeneratedQuestion>> outcome) =>
        _ => Task.FromResult(outcome());

    // Script Outcome, await Entered to know the generator is mid-call, then Release with a result or an exception.
    // While held, the call still honours its token: cancelling it throws OperationCanceledException.
    public sealed class GenerationGate
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<IReadOnlyList<GeneratedQuestion>> _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Completes once the generator has been called with this gate's outcome.
        public Task Entered => _entered.Task;

        public Func<CancellationToken, Task<IReadOnlyList<GeneratedQuestion>>> Outcome => async ct =>
        {
            _entered.TrySetResult();
            return await _release.Task.WaitAsync(ct);
        };

        public void Release(IReadOnlyList<GeneratedQuestion> questions) => _release.TrySetResult(questions);

        public void Release(Exception exception) => _release.TrySetException(exception);
    }
}
