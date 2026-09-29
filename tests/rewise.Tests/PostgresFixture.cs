using Microsoft.EntityFrameworkCore;
using rewise.Data;
using Testcontainers.PostgreSql;
using Xunit;

namespace rewise.Tests;

// One throwaway Postgres per test class (IClassFixture), not per test: a container start costs seconds.
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18") // must match docker-compose.yml
        .Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    // Same provider and naming convention as Program.cs; no current account, as outside a request.
    public RewiseDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<RewiseDbContext>()
            .UseNpgsql(_postgres.GetConnectionString())
            .UseSnakeCaseNamingConvention()
            .Options,
            new CurrentAccount());
}
