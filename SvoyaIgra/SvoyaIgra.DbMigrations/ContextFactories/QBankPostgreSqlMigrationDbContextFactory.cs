using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using SvoyaIgra.Dal;
using SvoyaIgra.DbMigrations.DbContexts;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.DbMigrations.ContextFactories
{
    public class QBankPostgreSqlMigrationDbContextFactory : IDesignTimeDbContextFactory<QBankDbMigrationPostgreSqlContext>
    {
        public QBankDbMigrationPostgreSqlContext CreateDbContext(string[] args)
        {
            var optionsBuilder = new DbContextOptionsBuilder<QBankDbMigrationPostgreSqlContext>();
            optionsBuilder.ConfigureDatabaseProvider(DatabaseProvider.PostgreSql, PostgreSqlMigrationsConnection.Get(), DbConstants.SchemaQBank);

            return new QBankDbMigrationPostgreSqlContext(optionsBuilder.Options);
        }
    }
}
