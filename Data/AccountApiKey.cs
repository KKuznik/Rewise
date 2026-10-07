namespace rewise.Data;

// The account's own model key (BYOK): the generation worker calls the model with it for the account's articles.
// Owned data under the FR-003 barrier, not a column on Account, which the barrier does not cover.
// At most one per account (unique index on account_id).
public sealed class AccountApiKey : IAccountOwned
{
    public Guid Id { get; set; }

    public Guid AccountId { get; set; }

    // Data Protection ciphertext of the key; the plaintext is never stored.
    public required string ProtectedKey { get; set; }

    // The last four characters, for the masked display; the only part of the key kept in clear.
    public required string Last4 { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
