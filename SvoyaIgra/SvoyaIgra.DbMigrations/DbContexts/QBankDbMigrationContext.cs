using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SvoyaIgra.DbMigrations.DbContexts
{
    public class QBankDbMigrationContext: DbContext
    {
        public QBankDbMigrationContext(DbContextOptions<QBankDbMigrationContext> options) : base(options) { }

        // For provider-specific subclasses, which get their own DbContextOptions<TSubclass>.
        protected QBankDbMigrationContext(DbContextOptions options) : base(options) { }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            optionsBuilder.EnableSensitiveDataLogging();
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.AddQBankModel();

            AddSeedData(modelBuilder);
        }

        /// <summary>Seed rows with explicit Ids; a subclass can skip them (e.g. a database filled by a data copy).</summary>
        protected virtual void AddSeedData(ModelBuilder modelBuilder)
        {
            Data.InitialData.CreateInitialData(modelBuilder);
        }
    }
}
