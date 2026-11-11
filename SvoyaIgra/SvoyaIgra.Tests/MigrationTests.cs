using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Shared.Entities;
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

    [Fact]
    public async Task Sessions_from_before_the_migration_are_played()
    {
        await using (var game = db.CreateGameMigrationContext())
        {
            // Back to the migration before AddSessionSetup, add a session the old way, then forward again.
            var applied = (await game.Database.GetAppliedMigrationsAsync()).ToList();
            var setup = applied.Single(m => m.EndsWith("_AddSessionSetup"));
            var before = applied[applied.IndexOf(setup) - 1];
            var migrator = game.GetService<IMigrator>();
            await migrator.MigrateAsync(before);

            var id = Guid.NewGuid();
            var createdAt = new DateTime(2026, 10, 1, 18, 30, 0, DateTimeKind.Utc);
            var sql = db.Provider == DatabaseProvider.PostgreSql
                ? """INSERT INTO "Game"."GameSessions" ("Id", "CreatedAt") VALUES ({0}, {1})"""
                : "INSERT INTO [Game].[GameSessions] ([Id], [CreatedAt]) VALUES ({0}, {1})";
            await game.Database.ExecuteSqlRawAsync(sql, id, createdAt);

            await migrator.MigrateAsync();

            await using var ctx = db.CreateContext();
            var session = await ctx.Set<GameSession>().SingleAsync(s => s.Id == id);
            Assert.Equal(session.CreatedAt, session.StartedAt);
            Assert.Equal(session.CreatedAt, session.FinishedAt);
            ctx.Remove(session);
            await ctx.SaveChangesAsync();
        }
    }
}

public sealed class MigrationTests_SqlServer(SqlServerTestDatabase db)
    : MigrationTests<SqlServerTestDatabase>(db), IClassFixture<SqlServerTestDatabase>;

public sealed class MigrationTests_PostgreSql(PostgreSqlTestDatabase db)
    : MigrationTests<PostgreSqlTestDatabase>(db), IClassFixture<PostgreSqlTestDatabase>;
