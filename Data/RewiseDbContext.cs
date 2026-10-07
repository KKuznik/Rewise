using System.Reflection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace rewise.Data;

// The single EF Core context for the app. An Identity user context without roles:
// the role model is flat (PRD), so no role tables are created.
// Not sealed only so the isolation tests can add a test-only owned entity through the protected constructor.
// It also holds the Data Protection key ring (IDataProtectionKeyContext), so the ring survives restarts and redeploys.
public class RewiseDbContext : IdentityUserContext<Account, Guid>, IDataProtectionKeyContext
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

    // Owned data (IAccountOwned): scoped to the current account by the barrier below.
    public DbSet<Article> Articles => Set<Article>();

    public DbSet<Question> Questions => Set<Question>();

    public DbSet<GenerationRequest> GenerationRequests => Set<GenerationRequest>();

    public DbSet<TestSession> TestSessions => Set<TestSession>();

    public DbSet<TestSessionQuestion> TestSessionQuestions => Set<TestSessionQuestion>();

    public DbSet<Answer> Answers => Set<Answer>();

    public DbSet<AccountApiKey> AccountApiKeys => Set<AccountApiKey>();

    // Not owned: the key ring belongs to the app, and Data Protection reads it in its own scope without an account.
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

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

        // Domain configuration. The account barrier (filter, FK to Account, account_id index) is added by the loop below.
        builder.Entity<Article>(article =>
        {
            article.Property(a => a.Title).HasMaxLength(200);
            article.Property(a => a.GenerationStatus).HasConversion<string>();
            // A uint row version maps to the xmin system column in Npgsql: no real column, no DDL.
            article.Property(a => a.Version).IsRowVersion();
            // The generation worker picks the oldest queued (or stale generating) article.
            article.HasIndex(a => new { a.GenerationStatus, a.UpdatedAt });
            // Articles are never deleted in the MVP (FR-006 excludes, it does not delete).
            article.HasMany(a => a.Questions).WithOne().HasForeignKey(q => q.ArticleId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Question>(question =>
        {
            question.HasIndex(q => new { q.ArticleId, q.Position }).IsUnique();
        });

        builder.Entity<GenerationRequest>(request =>
        {
            request.Property(r => r.Kind).HasConversion<string>();
            request.HasOne<Article>().WithMany().HasForeignKey(r => r.ArticleId).OnDelete(DeleteBehavior.Restrict);
            // The daily limit counts an account's requests in the last 24 hours.
            request.HasIndex(r => new { r.AccountId, r.RequestedAt });
        });

        builder.Entity<TestSession>(session =>
        {
            // Same xmin row version as Article: every answer touches the test, so concurrent last answers conflict.
            session.Property(s => s.Version).IsRowVersion();
            // Null for a cross-library session (S-05); articles are never deleted.
            session.HasOne<Article>().WithMany().HasForeignKey(s => s.ArticleId).OnDelete(DeleteBehavior.Restrict);
            // Partial unique indexes: at most one post-add test per article, and at most one unfinished test per article.
            // Filters are Postgres SQL over the snake_case column names.
            // Named indexes: two unnamed indexes over the same column would collapse into one.
            session.HasIndex(s => s.ArticleId, "PostAddPerArticle")
                .IsUnique()
                .HasFilter("is_post_add")
                .HasDatabaseName("ix_test_sessions_article_id_post_add");
            session.HasIndex(s => s.ArticleId, "OpenPerArticle")
                .IsUnique()
                .HasFilter("completed_at IS NULL")
                .HasDatabaseName("ix_test_sessions_article_id_open");
            // At most one unfinished cross-library session per account (S-05): the index, not a read in the endpoint,
            // decides a race between two starts. The per-article indexes above never see a NULL article_id.
            session.HasIndex(s => s.AccountId, "OpenSessionPerAccount")
                .IsUnique()
                .HasFilter("article_id IS NULL AND completed_at IS NULL")
                .HasDatabaseName("ix_test_sessions_account_id_open_session");
            // Post-add is the first test of an article (FR-008); a session without an article can never carry the flag,
            // so its answers always count as history for question selection (FR-011).
            session.ToTable(t => t.HasCheckConstraint(
                "ck_test_sessions_session_not_post_add", "article_id IS NOT NULL OR NOT is_post_add"));
        });

        builder.Entity<TestSessionQuestion>(item =>
        {
            item.HasOne<TestSession>().WithMany().HasForeignKey(q => q.TestSessionId).OnDelete(DeleteBehavior.Restrict);
            item.HasOne<Question>().WithMany().HasForeignKey(q => q.QuestionId).OnDelete(DeleteBehavior.Restrict);
            item.HasIndex(q => new { q.TestSessionId, q.Position }).IsUnique();
            // A question appears once per test; also the principal key of the answers' composite foreign key.
            item.HasAlternateKey(q => new { q.TestSessionId, q.QuestionId });
        });

        builder.Entity<AccountApiKey>(key =>
        {
            key.Property(k => k.ProtectedKey).IsRequired();
            key.Property(k => k.Last4).HasMaxLength(4).IsRequired();
            // One key per account: the index, not a read before the insert, decides two parallel first saves.
            // The same unnamed index the barrier loop adds on account_id, made unique here, so there is only one.
            key.HasIndex(k => k.AccountId).IsUnique();
        });

        builder.Entity<Answer>(answer =>
        {
            // FR-008 / CLAUDE.md: is_post_add boolean not null, copied from the test at write time, never defaulted.
            answer.Property(a => a.IsPostAdd).IsRequired();
            // An answer must name one of the test's frozen questions; the database rejects any other pair.
            answer.HasOne<TestSessionQuestion>()
                .WithMany()
                .HasForeignKey(a => new { a.TestSessionId, a.QuestionId })
                .HasPrincipalKey(q => new { q.TestSessionId, q.QuestionId })
                .OnDelete(DeleteBehavior.Restrict);
            // One answer per question of a test.
            answer.HasIndex(a => new { a.TestSessionId, a.QuestionId }).IsUnique();
            // Question selection (FR-011) reads an account's answer history per question, excluding post-add answers.
            answer.HasIndex(a => new { a.AccountId, a.QuestionId, a.IsPostAdd });
        });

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
