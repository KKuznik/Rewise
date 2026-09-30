using Microsoft.Extensions.Options;

namespace rewise.Sessions;

// FR-011: WeakQuestionShare of the places go to weak questions, the rest to mastered ones; a group short of its
// places is topped up from the other. Within each group the draw is weighted, without replacement
// (SessionQuestionWeights), and the result is shuffled so weak questions do not always come first.
public sealed class WeightedSessionQuestionSelector : ISessionQuestionSelector
{
    private readonly CrossLibrarySessionOptions _options;
    private readonly TimeProvider _time;
    private readonly Random _random;

    // The only constructor DI can see: always Random.Shared, which is safe to share across requests in a singleton.
    public WeightedSessionQuestionSelector(IOptions<CrossLibrarySessionOptions> options, TimeProvider time)
        : this(options, time, Random.Shared)
    {
    }

    // For tests only (a seeded Random, not thread-safe); internal, so a Random registered in DI can never reach it.
    internal WeightedSessionQuestionSelector(IOptions<CrossLibrarySessionOptions> options, TimeProvider time, Random random)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(random);

        _options = options.Value;
        _time = time;
        _random = random;
    }

    public IReadOnlyList<Guid> Select(IReadOnlyList<SessionCandidate> candidates, int count)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, candidates.Count);

        var now = _time.GetUtcNow();
        var weak = new List<(Guid Id, double Weight)>();
        var mastered = new List<(Guid Id, double Weight)>();
        foreach (var candidate in candidates)
        {
            var group = SessionQuestionWeights.IsWeak(candidate) ? weak : mastered;
            group.Add((candidate.QuestionId, SessionQuestionWeights.Weight(candidate, now)));
        }

        // Places per group; a shortage in one group goes to the other, so the session always has `count` questions.
        var weakPlaces = (int)Math.Round(count * _options.WeakQuestionShare, MidpointRounding.AwayFromZero);
        var masteredPlaces = count - weakPlaces;
        if (weak.Count < weakPlaces)
        {
            masteredPlaces += weakPlaces - weak.Count;
            weakPlaces = weak.Count;
        }
        else if (mastered.Count < masteredPlaces)
        {
            weakPlaces += masteredPlaces - mastered.Count;
            masteredPlaces = mastered.Count;
        }

        var selected = new List<Guid>(count);
        selected.AddRange(DrawWeighted(weak, weakPlaces));
        selected.AddRange(DrawWeighted(mastered, masteredPlaces));

        var ordered = selected.ToArray();
        _random.Shuffle(ordered);
        return ordered;
    }

    // Efraimidis–Spirakis: key ln(u) / w per item, the `take` largest keys win. u is in (0, 1], so ln(u) is finite;
    // every weight is > 0, so every item keeps a chance.
    private IEnumerable<Guid> DrawWeighted(List<(Guid Id, double Weight)> group, int take) =>
        group
            .Select(item => (item.Id, Key: Math.Log(1 - _random.NextDouble()) / item.Weight))
            .ToList()
            .OrderByDescending(item => item.Key)
            .Take(take)
            .Select(item => item.Id);
}
