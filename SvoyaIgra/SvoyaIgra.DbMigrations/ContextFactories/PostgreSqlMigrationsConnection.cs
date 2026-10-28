using Microsoft.Extensions.Configuration;

namespace SvoyaIgra.DbMigrations.ContextFactories
{
    /// <summary>
    /// Connection string for PostgreSQL migrations: the schema owner role, never the app role.
    /// Deliberately no fallback to SvoyaIgraDbContext (the app's string).
    /// </summary>
    internal static class PostgreSqlMigrationsConnection
    {
        public const string Name = "SvoyaIgraDbMigrations";

        public static string Get()
        {
            DotNetEnv.Env.NoClobber().TraversePath().Load(); // real environment variables win over .env
            var config = new ConfigurationBuilder()
                .SetBasePath(Directory.GetCurrentDirectory())
                .AddJsonFile("appsettings.json", false, true)
                .AddEnvironmentVariables()
                .Build();

            var connectionString = config.GetConnectionString(Name);
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException(
                    $"Set ConnectionStrings__{Name} (in .env or the environment) to the PostgreSQL schema owner's connection string.");
            return connectionString;
        }
    }
}
