namespace rewise.Data;

// The one place the current account id lives (FR-003): a request's, or the generation job's. Null otherwise:
// the Development startup check, `dotnet ef`, and test contexts built without an account.
public interface ICurrentAccount
{
    Guid? Id { get; }
}

// Scoped. Only the /api group filter or the generation worker (for one job) sets Id; everything else reads it through ICurrentAccount.
public sealed class CurrentAccount : ICurrentAccount
{
    public Guid? Id { get; set; }
}
