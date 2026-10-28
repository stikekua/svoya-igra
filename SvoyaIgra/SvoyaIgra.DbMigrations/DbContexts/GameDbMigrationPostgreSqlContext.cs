using Microsoft.EntityFrameworkCore;

namespace SvoyaIgra.DbMigrations.DbContexts
{
    /// <summary>Game migrations for PostgreSQL (folder Migrations/Game/PostgreSql).</summary>
    public class GameDbMigrationPostgreSqlContext : GameDbMigrationContext
    {
        public GameDbMigrationPostgreSqlContext(DbContextOptions<GameDbMigrationPostgreSqlContext> options) : base(options) { }
    }
}
