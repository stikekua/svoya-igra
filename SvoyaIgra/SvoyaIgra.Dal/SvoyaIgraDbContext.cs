using Microsoft.EntityFrameworkCore;

namespace SvoyaIgra.Dal;

/// <summary>The app model: QBank and Game schemas. Migrations live in SvoyaIgra.DbMigrations.</summary>
public class SvoyaIgraDbContext : DbContext
{
    public SvoyaIgraDbContext(DbContextOptions<SvoyaIgraDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.AddQBankModel();
        modelBuilder.AddGameModel();
    }
}
