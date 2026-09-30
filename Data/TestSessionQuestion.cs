namespace rewise.Data;

// A question frozen into a test when it starts, with its order, so resuming and scoring a test
// never depend on the later state of the library.
public sealed class TestSessionQuestion : IAccountOwned
{
    public Guid Id { get; set; }

    public Guid AccountId { get; set; }

    public Guid TestSessionId { get; set; }

    public Guid QuestionId { get; set; }

    // Order within the test, 1..N; unique per test.
    public int Position { get; set; }
}
