using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace rewise.Data;

// The single EF Core context for the app. An Identity user context without roles:
// the role model is flat (PRD), so no role tables are created.
public sealed class RewiseDbContext(DbContextOptions<RewiseDbContext> options)
    : IdentityUserContext<Account, Guid>(options)
{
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
    }
}
