using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.DbMigrations.DbContexts;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Tests.Infrastructure;

/// <summary>
/// A throwaway database created by the real migrations and dropped afterwards, configured the
/// same way the apps configure theirs. One subclass per provider; tests are written once.
/// </summary>
public abstract class TestDatabase : IAsyncLifetime
{
    public string Name { get; } = $"SvoyaIgra_Tests_{Guid.NewGuid():N}"[..28];

    public abstract DatabaseProvider Provider { get; }

    public abstract string ConnectionString { get; }

    public SvoyaIgraDbContext CreateContext() => new(Options<SvoyaIgraDbContext>());

    public IDbContextFactory<SvoyaIgraDbContext> ContextFactory => new Factory(this);

    public QBankDbMigrationContext CreateQBankMigrationContext() =>
        new(Options<QBankDbMigrationContext>(DbConstants.SchemaQBank));

    public GameDbMigrationContext CreateGameMigrationContext() =>
        new(Options<GameDbMigrationContext>(DbConstants.SchemaGame));

    public async Task InitializeAsync()
    {
        await using (var qbank = CreateQBankMigrationContext()) await qbank.Database.MigrateAsync();
        await using (var game = CreateGameMigrationContext()) await game.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var ctx = CreateContext();
        await ctx.Database.EnsureDeletedAsync();
    }

    /// <summary>Removes all rows, including the seed data, so each test starts empty.</summary>
    public async Task ResetAsync()
    {
        await using var ctx = CreateContext();
        await ctx.Set<GameSession>().ExecuteDeleteAsync();
        await ctx.Set<Question>().ExecuteDeleteAsync();
        await ctx.Set<Topic>().ExecuteDeleteAsync();
        await ctx.Set<Author>().ExecuteDeleteAsync();
    }

    private DbContextOptions<TContext> Options<TContext>(string? migrationsHistorySchema = null) where TContext : DbContext
    {
        var builder = new DbContextOptionsBuilder<TContext>();
        builder.ConfigureDatabaseProvider(Provider, ConnectionString, migrationsHistorySchema);
        return builder.Options;
    }

    private sealed class Factory(TestDatabase db) : IDbContextFactory<SvoyaIgraDbContext>
    {
        public SvoyaIgraDbContext CreateDbContext() => db.CreateContext();
    }
}

public sealed class SqlServerTestDatabase : TestDatabase
{
    public override DatabaseProvider Provider => DatabaseProvider.SqlServer;

    public override string ConnectionString =>
        $@"Server=(localDb)\MSSQLLocalDB;Database={Name};Trusted_Connection=True";
}
