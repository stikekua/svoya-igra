using Microsoft.EntityFrameworkCore;

namespace SvoyaIgra.DbMigrations.DbContexts
{
    /// <summary>
    /// QBank migrations for PostgreSQL (folder Migrations/QBank/PostgreSql). Same model, no seed rows:
    /// a PostgreSQL database is filled by copying data, and explicit-Id seeds would collide with it.
    /// </summary>
    public class QBankDbMigrationPostgreSqlContext : QBankDbMigrationContext
    {
        public QBankDbMigrationPostgreSqlContext(DbContextOptions<QBankDbMigrationPostgreSqlContext> options) : base(options) { }

        protected override void AddSeedData(ModelBuilder modelBuilder) { }
    }
}
