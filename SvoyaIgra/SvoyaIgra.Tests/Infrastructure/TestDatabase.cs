using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.DbMigrations.DbContexts;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;
using Npgsql;
using Testcontainers.PostgreSql;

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

    /// <summary>The migration contexts this provider deploys with (PostgreSQL has its own subclasses).</summary>
    public virtual QBankDbMigrationContext CreateQBankMigrationContext() =>
        new(Options<QBankDbMigrationContext>(DbConstants.SchemaQBank));

    public virtual GameDbMigrationContext CreateGameMigrationContext() =>
        new(Options<GameDbMigrationContext>(DbConstants.SchemaGame));

    public virtual async ValueTask InitializeAsync()
    {
        await using (var qbank = CreateQBankMigrationContext()) await qbank.Database.MigrateAsync();
        await using (var game = CreateGameMigrationContext()) await game.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await using var ctx = CreateContext();
        await ctx.Database.EnsureDeletedAsync();
    }

    /// <summary>Removes all rows, including the seed data, so each test starts empty.</summary>
    public async Task ResetAsync()
    {
        await using var ctx = CreateContext();
        await ctx.Set<GameScoreEvent>().ExecuteDeleteAsync();
        await ctx.Set<GameSessionPlayer>().ExecuteDeleteAsync();
        await ctx.Set<GameSessionNote>().ExecuteDeleteAsync();
        await ctx.Set<GameSessionCell>().ExecuteDeleteAsync();
        await ctx.Set<GameSessionTeamMember>().ExecuteDeleteAsync();
        await ctx.Set<GameSessionTeam>().ExecuteDeleteAsync();
        await ctx.Set<GameSession>().ExecuteDeleteAsync();
        await ctx.Set<SibotReview>().ExecuteDeleteAsync();
        await ctx.Set<Question>().ExecuteDeleteAsync();
        await ctx.Set<Topic>().ExecuteDeleteAsync();
        await ctx.Set<Person>().ExecuteDeleteAsync();
        await ctx.Set<Author>().ExecuteDeleteAsync();
    }

    protected DbContextOptions<TContext> Options<TContext>(string? migrationsHistorySchema = null) where TContext : DbContext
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
        $@"Server={Environment.GetEnvironmentVariable("SVOYAIGRA_TESTS_SQLSERVER") ?? @"(localDb)\MSSQLLocalDB"};Database={Name};Trusted_Connection=True";
}

/// <summary>
/// A database in a PostgreSQL container shared by the whole test run (needs Docker).
/// Same major version as the home server.
/// </summary>
public sealed class PostgreSqlTestDatabase : TestDatabase
{
    private static readonly Lazy<Task<PostgreSqlContainer>> Container = new(async () =>
    {
        var container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await container.StartAsync();
        return container;
    });

    private string? _connectionString;

    public override DatabaseProvider Provider => DatabaseProvider.PostgreSql;

    public override string ConnectionString =>
        _connectionString ?? throw new InvalidOperationException("The PostgreSQL container is not started yet.");

    public override QBankDbMigrationContext CreateQBankMigrationContext() =>
        new QBankDbMigrationPostgreSqlContext(Options<QBankDbMigrationPostgreSqlContext>(DbConstants.SchemaQBank));

    public override GameDbMigrationContext CreateGameMigrationContext() =>
        new GameDbMigrationPostgreSqlContext(Options<GameDbMigrationPostgreSqlContext>(DbConstants.SchemaGame));

    public override async ValueTask InitializeAsync()
    {
        var container = await Container.Value;
        _connectionString = new NpgsqlConnectionStringBuilder(container.GetConnectionString())
        {
            Database = Name.ToLowerInvariant(),
        }.ConnectionString;
        await base.InitializeAsync();
    }
}
