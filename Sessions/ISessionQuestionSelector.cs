namespace rewise.Sessions;

// Picks the questions of a new cross-library session from the account's pool.
// Behind an interface so that selection from answer history (FR-011, S-06) replaces only the implementation.
public interface ISessionQuestionSelector
{
    // Returns `count` distinct ids from `pool`, in session order (position 1 first).
    // The caller checks the threshold; `count` above the pool size throws ArgumentOutOfRangeException.
    Task<IReadOnlyList<Guid>> SelectAsync(IReadOnlyCollection<Guid> pool, int count, CancellationToken cancellationToken);
}
