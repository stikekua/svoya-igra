using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using SvoyaIgra.Dal;
using SvoyaIgra.DbMigrations.DbContexts;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.DbMigrations.ContextFactories
{
    public class GamePostgreSqlMigrationDbContextFactory : IDesignTimeDbContextFactory<GameDbMigrationPostgreSqlContext>
    {
        public GameDbMigrationPostgreSqlContext CreateDbContext(string[] args)
        {
            var optionsBuilder = new DbContextOptionsBuilder<GameDbMigrationPostgreSqlContext>();
            optionsBuilder.ConfigureDatabaseProvider(DatabaseProvider.PostgreSql, PostgreSqlMigrationsConnection.Get(), DbConstants.SchemaGame);

            return new GameDbMigrationPostgreSqlContext(optionsBuilder.Options);
        }
    }
}
