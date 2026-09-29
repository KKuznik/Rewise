namespace rewise.Data;

// The one place a request's account id lives (FR-003). Null outside a request:
// the Development startup check, `dotnet ef`, and test contexts built without an account.
public interface ICurrentAccount
{
    Guid? Id { get; }
}

// Scoped. Only the /api group filter sets Id; everything else reads it through ICurrentAccount.
public sealed class CurrentAccount : ICurrentAccount
{
    public Guid? Id { get; set; }
}
