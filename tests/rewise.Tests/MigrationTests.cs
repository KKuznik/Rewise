using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace rewise.Tests;

// Applies every migration to a fresh, empty Postgres of the production major version.
public sealed class MigrationTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Migrations_apply_to_an_empty_database()
    {
        await using var db = postgres.CreateContext();

        await db.Database.MigrateAsync();

        var applied = await db.Database.GetAppliedMigrationsAsync();
        Assert.Contains(applied, id => id.EndsWith("_InitialBaseline", StringComparison.Ordinal));
        Assert.Contains(applied, id => id.EndsWith("_AddAccounts", StringComparison.Ordinal));
        Assert.Contains(applied, id => id.EndsWith("_AddArticles", StringComparison.Ordinal));

        var pending = await db.Database.GetPendingMigrationsAsync();
        Assert.Empty(pending);
    }

    // A model change without `dotnet ef migrations add` would pass the test above unnoticed.
    // EF Core 8 has no HasPendingModelChanges() (EF 9+), so compare the snapshot with the model directly.
    [Fact]
    public void Model_has_no_changes_missing_a_migration()
    {
        using var db = postgres.CreateContext();

        var snapshot = db.GetService<IMigrationsAssembly>().ModelSnapshot;
        Assert.NotNull(snapshot);

        var snapshotModel = snapshot.Model is IMutableModel mutable ? mutable.FinalizeModel() : snapshot.Model;
        snapshotModel = db.GetService<IModelRuntimeInitializer>().Initialize(snapshotModel, designTime: true);
        var currentModel = db.GetService<IDesignTimeModel>().Model;

        var differences = db.GetService<IMigrationsModelDiffer>().GetDifferences(
            snapshotModel.GetRelationalModel(), currentModel.GetRelationalModel());

        Assert.Empty(differences);
    }
}
