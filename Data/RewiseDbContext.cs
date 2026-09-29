using System.Reflection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace rewise.Data;

// The single EF Core context for the app. An Identity user context without roles:
// the role model is flat (PRD), so no role tables are created.
// Not sealed only so the isolation tests can add a test-only owned entity through the protected constructor.
public class RewiseDbContext : IdentityUserContext<Account, Guid>
{
    private static readonly MethodInfo ApplyAccountBarrierMethod =
        typeof(RewiseDbContext).GetMethod(nameof(ApplyAccountBarrier), BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException($"{nameof(ApplyAccountBarrier)} not found.");

    // Kept as a reference, not a copied value: the /api filter sets the id after the context may already exist.
    private readonly ICurrentAccount _currentAccount;

    public RewiseDbContext(DbContextOptions<RewiseDbContext> options, ICurrentAccount currentAccount)
        : base(options)
    {
        _currentAccount = currentAccount;
    }

    protected RewiseDbContext(DbContextOptions options, ICurrentAccount currentAccount)
        : base(options)
    {
        _currentAccount = currentAccount;
    }

    // A context member, so EF re-reads it on every query; a value read in OnModelCreating would be cached with the model.
    public Guid? CurrentAccountId => _currentAccount.Id;

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Identity names its tables and two indexes explicitly (AspNetUsers, EmailIndex, ...),
        // and UseSnakeCaseNamingConvention() does not override explicit names. Restate them in snake_case.
        builder.Entity<Account>(account =>
        {
            account.ToTable("asp_net_users");
            account.HasIndex(a => a.NormalizedEmail).HasDatabaseName("ix_asp_net_users_normalized_email");
            account.HasIndex(a => a.NormalizedUserName).HasDatabaseName("ix_asp_net_users_normalized_user_name");
        });
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("asp_net_user_claims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("asp_net_user_logins");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("asp_net_user_tokens");

        // Last, so it sees every entity: DbSet discovery and entities a derived context registers before calling base.
        // Root types only; a query filter belongs on the root of a hierarchy. An owned type under a root that is not
        // owned would get no barrier at all, so it fails the model instead of being skipped.
        var unprotected = builder.Model.GetEntityTypes()
            .Where(type => type.BaseType is not null &&
                           typeof(IAccountOwned).IsAssignableFrom(type.ClrType) &&
                           !typeof(IAccountOwned).IsAssignableFrom(type.GetRootType().ClrType))
            .Select(type => type.DisplayName())
            .ToList();
        if (unprotected.Count > 0)
        {
            throw new InvalidOperationException(
                $"{string.Join(", ", unprotected)} implement {nameof(IAccountOwned)} but the root of their hierarchy " +
                $"does not; put {nameof(IAccountOwned)} on the root so the account barrier applies.");
        }

        var ownedTypes = builder.Model.GetEntityTypes()
            .Where(type => type.BaseType is null && typeof(IAccountOwned).IsAssignableFrom(type.ClrType))
            .Select(type => type.ClrType)
            .ToList();
        foreach (var clrType in ownedTypes)
        {
            ApplyAccountBarrierMethod.MakeGenericMethod(clrType).Invoke(this, [builder]);
        }
    }

    private void ApplyAccountBarrier<TEntity>(ModelBuilder builder)
        where TEntity : class, IAccountOwned
    {
        builder.Entity<TEntity>(entity =>
        {
            // Fail-closed: with no current account the comparison is against null, which a Guid column never equals.
            entity.HasQueryFilter(e => e.AccountId == CurrentAccountId);
            entity.HasOne<Account>().WithMany().HasForeignKey(e => e.AccountId).IsRequired().OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => e.AccountId);
            // UPDATE and DELETE also match on account_id, so an attached row whose AccountId is forged
            // to the caller's own touches nothing in the database (DbUpdateConcurrencyException).
            entity.Property(e => e.AccountId).IsConcurrencyToken();
        });
    }

    // The other SaveChanges overloads route through these two.
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnforceAccountBarrier();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnforceAccountBarrier();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // The write side of the barrier: a new row belongs to the current account, and only the current account's
    // rows can be changed or removed. Attach/Update/Remove bypass the query filter, so reads alone are not enough.
    private void EnforceAccountBarrier()
    {
        foreach (var entry in ChangeTracker.Entries<IAccountOwned>())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            if (CurrentAccountId is not { } accountId)
            {
                throw new InvalidOperationException(
                    $"Cannot write {entry.Metadata.DisplayName()} without a current account.");
            }

            if (entry.State == EntityState.Added)
            {
                entry.Entity.AccountId = accountId;
                continue;
            }

            var property = entry.Property(e => e.AccountId);
            if (property.OriginalValue != accountId)
            {
                throw new InvalidOperationException(
                    $"{entry.Metadata.DisplayName()} belongs to another account.");
            }
            if (property.CurrentValue != accountId)
            {
                throw new InvalidOperationException(
                    $"{nameof(IAccountOwned.AccountId)} of {entry.Metadata.DisplayName()} cannot change.");
            }
        }
    }
}
