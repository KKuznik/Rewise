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
        Assert.Contains(applied, id => id.EndsWith("_AddTestSessions", StringComparison.Ordinal));
        Assert.Contains(applied, id => id.EndsWith("_AddCrossLibrarySessions", StringComparison.Ordinal));
        Assert.Contains(applied, id => id.EndsWith("_AddArticleDrawExclusion", StringComparison.Ordinal));
        Assert.Contains(applied, id => id.EndsWith("_AddAccountApiKeys", StringComparison.Ordinal));

        var pending = await db.Database.GetPendingMigrationsAsync();
        Assert.Empty(pending);
    }

    // FR-008 / CLAUDE.md: the post-add distinction cannot be reconstructed later, so the column must exist
    // as boolean NOT NULL with no default that would hide an answer saved without it.
    [Fact]
    public async Task Answers_is_post_add_is_a_non_null_boolean_without_a_default()
    {
        await using var db = postgres.CreateContext();
        await db.Database.MigrateAsync();

        // Test-only raw SQL over information_schema: checks the schema, not owned data access in app code.
        // The snake_case convention also maps ColumnInfo, so the columns keep their own names.
        var columns = await db.Database
            .SqlQuery<ColumnInfo>($"""
                select data_type, is_nullable, column_default
                from information_schema.columns
                where table_schema = current_schema() and table_name = 'answers' and column_name = 'is_post_add'
                """)
            .ToListAsync();

        var column = Assert.Single(columns);
        Assert.Equal("boolean", column.DataType);
        Assert.Equal("NO", column.IsNullable);
        Assert.Null(column.ColumnDefault);
    }

    // FR-006: null means the article is in the draw, so the column must be nullable with no default that would
    // exclude existing articles (or newly added ones) without the owner asking.
    [Fact]
    public async Task Articles_excluded_from_draw_at_is_a_nullable_timestamp_without_a_default()
    {
        await using var db = postgres.CreateContext();
        await db.Database.MigrateAsync();

        // Test-only raw SQL over information_schema, as above.
        var columns = await db.Database
            .SqlQuery<ColumnInfo>($"""
                select data_type, is_nullable, column_default
                from information_schema.columns
                where table_schema = current_schema() and table_name = 'articles' and column_name = 'excluded_from_draw_at'
                """)
            .ToListAsync();

        var column = Assert.Single(columns);
        Assert.Equal("timestamp with time zone", column.DataType);
        Assert.Equal("YES", column.IsNullable);
        Assert.Null(column.ColumnDefault);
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

    public sealed class ColumnInfo
    {
        public required string DataType { get; init; }

        public required string IsNullable { get; init; }

        public string? ColumnDefault { get; init; }
    }
}
