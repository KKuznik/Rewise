namespace rewise.Sessions;

// Picks the questions of a new cross-library session from the account's pool (FR-011).
// A pure function over the candidates and their history: the caller loads the pool, the selector does no I/O.
public interface ISessionQuestionSelector
{
    // Returns `count` distinct ids from `candidates`, in session order (position 1 first); `candidates` is not modified.
    // The caller checks the threshold; a negative `count` or one above the candidate count throws ArgumentOutOfRangeException.
    IReadOnlyList<Guid> Select(IReadOnlyList<SessionCandidate> candidates, int count);
}
