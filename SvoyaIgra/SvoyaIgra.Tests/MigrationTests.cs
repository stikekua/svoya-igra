using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Tests.Infrastructure;

namespace SvoyaIgra.Tests;

/// <summary>The fixture builds an empty database from the migrations; these check the result.</summary>
public abstract class MigrationTests<TDb>(TDb db) where TDb : TestDatabase
{
    [Fact]
    public async Task All_migrations_are_applied_to_an_empty_database()
    {
        await using var qbank = db.CreateQBankMigrationContext();
        await using var game = db.CreateGameMigrationContext();

        Assert.Empty(await qbank.Database.GetPendingMigrationsAsync());
        Assert.Empty(await game.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public void Model_matches_the_latest_migration()
    {
        using var qbank = db.CreateQBankMigrationContext();
        using var game = db.CreateGameMigrationContext();

        Assert.False(qbank.Database.HasPendingModelChanges());
        Assert.False(game.Database.HasPendingModelChanges());
    }
}

public sealed class MigrationTests_SqlServer(SqlServerTestDatabase db)
    : MigrationTests<SqlServerTestDatabase>(db), IClassFixture<SqlServerTestDatabase>;

public sealed class MigrationTests_PostgreSql(PostgreSqlTestDatabase db)
    : MigrationTests<PostgreSqlTestDatabase>(db), IClassFixture<PostgreSqlTestDatabase>;
