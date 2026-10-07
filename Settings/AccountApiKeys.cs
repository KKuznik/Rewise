using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using rewise.Data;

namespace rewise.Settings;

// The one place that encrypts and decrypts the account's model key: endpoints and the generation worker go through
// it and never touch IDataProtector. Scoped, over the context of the current account, so every read and write passes
// the FR-003 barrier: the query filter limits it to the caller's own key, SaveChanges stamps and guards the account.
public sealed class AccountApiKeys
{
    // Versioned, so a later change of format can use a new purpose without misreading old ciphertext.
    public const string ProtectorPurpose = "Rewise.AccountApiKey.v1";

    private const int VisibleSuffixLength = 4;

    // The unique index on account_id (RewiseDbContext): one key per account.
    private const string OneKeyPerAccountIndex = "ix_account_api_keys_account_id";

    private readonly RewiseDbContext _db;
    private readonly IDataProtector _protector;
    private readonly TimeProvider _time;

    public AccountApiKeys(RewiseDbContext db, IDataProtectionProvider dataProtection, TimeProvider time)
    {
        _db = db;
        _protector = dataProtection.CreateProtector(ProtectorPurpose);
        _time = time;
    }

    // What the settings screen shows; never decrypts.
    public async Task<AccountApiKeyStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        var key = await _db.AccountApiKeys
            .AsNoTracking()
            .Select(k => new { k.Last4, k.UpdatedAt })
            .SingleOrDefaultAsync(cancellationToken);
        return key is null
            ? new AccountApiKeyStatus(Configured: false, Last4: null, UpdatedAt: null)
            : new AccountApiKeyStatus(Configured: true, key.Last4, key.UpdatedAt);
    }

    // The plaintext key, for the generation processor only (it runs in the article owner's account scope).
    // Never log, return or put it in an exception message.
    public async Task<string?> GetPlaintextAsync(CancellationToken cancellationToken)
    {
        var protectedKey = await _db.AccountApiKeys
            .AsNoTracking()
            .Select(k => k.ProtectedKey)
            .SingleOrDefaultAsync(cancellationToken);
        return protectedKey is null ? null : _protector.Unprotect(protectedKey);
    }

    // Adds the account's key or replaces the one it has. Two parallel first saves both see no row; the unique index
    // on account_id lets one insert win, and the other gets Conflict instead of a 500. A replace that races a remove
    // (or another replace) matches no row and is a Conflict too.
    public async Task<AccountApiKeySaveResult> SaveAsync(string plaintext, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(plaintext);

        var protectedKey = _protector.Protect(plaintext);
        var last4 = plaintext[^Math.Min(VisibleSuffixLength, plaintext.Length)..];
        var now = _time.GetUtcNow();

        var key = await _db.AccountApiKeys.SingleOrDefaultAsync(cancellationToken);
        if (key is null)
        {
            _db.AccountApiKeys.Add(new AccountApiKey { ProtectedKey = protectedKey, Last4 = last4, UpdatedAt = now });
        }
        else
        {
            key.ProtectedKey = protectedKey;
            key.Last4 = last4;
            key.UpdatedAt = now;
        }

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            return AccountApiKeySaveResult.Saved;
        }
        catch (DbUpdateConcurrencyException)
        {
            _db.ChangeTracker.Clear();
            return AccountApiKeySaveResult.Conflict;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                                           {
                                               SqlState: PostgresErrorCodes.UniqueViolation,
                                               ConstraintName: OneKeyPerAccountIndex,
                                           })
        {
            _db.ChangeTracker.Clear();
            return AccountApiKeySaveResult.Conflict;
        }
    }

    // Removes the account's key; nothing to do when it has none. A remove racing another remove is not an error.
    public async Task RemoveAsync(CancellationToken cancellationToken)
    {
        var key = await _db.AccountApiKeys.SingleOrDefaultAsync(cancellationToken);
        if (key is null)
        {
            return;
        }

        _db.AccountApiKeys.Remove(key);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Already gone: the end state is the one asked for.
            _db.ChangeTracker.Clear();
        }
    }
}

public sealed record AccountApiKeyStatus(bool Configured, string? Last4, DateTimeOffset? UpdatedAt);

public enum AccountApiKeySaveResult
{
    Saved,

    // A parallel save or remove of the same account's key won; the caller may retry.
    Conflict,
}
