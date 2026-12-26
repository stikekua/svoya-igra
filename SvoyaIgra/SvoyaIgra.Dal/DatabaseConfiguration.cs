using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Dal;

public static class DatabaseConfiguration
{
    public const string ProviderKey = "Database:Provider";
    public const string ConnectionStringName = "SvoyaIgraDbContext";

    /// <summary>
    /// Registers <see cref="SvoyaIgraDbContext"/> as a factory (short-lived contexts per operation)
    /// and the Dal services, for the provider and connection string in <paramref name="config"/>.
    /// </summary>
    public static IServiceCollection AddSvoyaIgraDb(this IServiceCollection services, IConfiguration config)
    {
        var provider = GetDatabaseProvider(config);
        var connectionString = config.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException($"Missing connection string '{ConnectionStringName}'.");

        services.AddDbContextFactory<SvoyaIgraDbContext>(options => options.ConfigureDatabaseProvider(provider, connectionString));

        services.AddSingleton<IAuthorService, AuthorService>();
        services.AddSingleton<ITopicService, TopicService>();
        services.AddSingleton<IQuestionService, QuestionService>();
        services.AddSingleton<IGameService, GameService>();
        services.AddSingleton<IGameResultsService, GameResultsService>();
        services.AddSingleton<ISessionSetupService, SessionSetupService>();
        services.AddSingleton<IAwayService, AwayService>();
        services.AddSingleton<IQuestionBankService, QuestionBankService>();

        return services;
    }

    public static DatabaseProvider GetDatabaseProvider(IConfiguration config)
    {
        var configured = config[ProviderKey];
        if (string.IsNullOrWhiteSpace(configured)) return DatabaseProvider.SqlServer;

        return Enum.TryParse<DatabaseProvider>(configured, ignoreCase: true, out var provider)
            ? provider
            : throw new InvalidOperationException(
                $"Unsupported {ProviderKey} '{configured}'. Use {string.Join(" or ", Enum.GetNames<DatabaseProvider>())}.");
    }

    public static DbContextOptionsBuilder ConfigureDatabaseProvider(
        this DbContextOptionsBuilder options, DatabaseProvider provider, string connectionString,
        string? migrationsHistorySchema = null)
    {
        return provider switch
        {
            DatabaseProvider.SqlServer => options.UseSqlServer(connectionString, o =>
            {
                if (migrationsHistorySchema != null) o.MigrationsHistoryTable("__EFMigrationsHistory", migrationsHistorySchema);
            }),
            DatabaseProvider.PostgreSql => options.UseNpgsql(connectionString, o =>
            {
                if (migrationsHistorySchema != null) o.MigrationsHistoryTable("__EFMigrationsHistory", migrationsHistorySchema);
            }),
            _ => throw new NotSupportedException($"{provider} is not supported."),
        };
    }
}
