using Microsoft.EntityFrameworkCore;
using rewise.Data;
using Testcontainers.PostgreSql;
using Xunit;

namespace rewise.Tests;

// Applies every migration to a fresh, empty Postgres of the production major version.
public sealed class MigrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18") // must match docker-compose.yml
        .Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    [Fact]
    public async Task Migrations_apply_to_an_empty_database()
    {
        var options = new DbContextOptionsBuilder<RewiseDbContext>()
            .UseNpgsql(_postgres.GetConnectionString())
            .UseSnakeCaseNamingConvention()
            .Options;

        await using var db = new RewiseDbContext(options);

        await db.Database.MigrateAsync();

        var applied = await db.Database.GetAppliedMigrationsAsync();
        Assert.Contains(applied, id => id.EndsWith("_InitialBaseline", StringComparison.Ordinal));

        var pending = await db.Database.GetPendingMigrationsAsync();
        Assert.Empty(pending);
    }
}
