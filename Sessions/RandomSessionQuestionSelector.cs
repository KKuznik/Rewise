namespace rewise.Sessions;

// S-05: uniform sampling without replacement over the whole pool, in random order. No answer history yet (FR-011 is S-06).
public sealed class RandomSessionQuestionSelector : ISessionQuestionSelector
{
    public Task<IReadOnlyList<Guid>> SelectAsync(
        IReadOnlyCollection<Guid> pool, int count, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, pool.Count);

        // A copy, so the caller's collection is never reordered; the shuffle order is the session order.
        var shuffled = pool.ToArray();
        Random.Shared.Shuffle(shuffled);
        IReadOnlyList<Guid> selected = shuffled[..count];
        return Task.FromResult(selected);
    }
}
