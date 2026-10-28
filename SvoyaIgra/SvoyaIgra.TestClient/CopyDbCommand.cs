using SvoyaIgra.Dal;
using SvoyaIgra.Shared.Entities;
using Microsoft.EntityFrameworkCore;

namespace SvoyaIgra.TestClient;

/// <summary>
/// Non-interactive: copy the whole database into a freshly migrated, empty one (any provider to any provider).
///
///   dotnet run --project SvoyaIgra/SvoyaIgra.TestClient -- copy-db
///       --from-provider SqlServer --from "&lt;source cs&gt;" --to-provider PostgreSql --to "&lt;target cs&gt;"
///       [--source-times local|utc] [--allow-azure] [--verify-only]
///
/// --source-times: how the source stores GameSessions.CreatedAt without a time zone. Default: local for a
/// SQL Server source (games before 2026-10-28 were saved in local time), utc otherwise.
/// --verify-only: only compare an existing copy.
/// Exit code 0 = copied and every table matches, 1 = mismatch, 2 = error, 3 = bad arguments.
/// </summary>
static class CopyDbCommand
{
    public const string Name = "copy-db";

    public static int Run(string[] args)
    {
        string? from = null, to = null, times = null;
        DatabaseProvider fromProvider = DatabaseProvider.SqlServer, toProvider = DatabaseProvider.PostgreSql;
        var allowAzure = false;
        var verifyOnly = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--from" when i + 1 < args.Length: from = args[++i]; break;
                case "--to" when i + 1 < args.Length: to = args[++i]; break;
                case "--from-provider" when i + 1 < args.Length: fromProvider = Enum.Parse<DatabaseProvider>(args[++i], true); break;
                case "--to-provider" when i + 1 < args.Length: toProvider = Enum.Parse<DatabaseProvider>(args[++i], true); break;
                case "--source-times" when i + 1 < args.Length: times = args[++i]; break;
                case "--allow-azure": allowAzure = true; break;
                case "--verify-only": verifyOnly = true; break;
                default:
                    Console.Error.WriteLine($"Unknown argument {args[i]}.");
                    return 3;
            }
        }
        if (from == null || to == null)
        {
            Console.Error.WriteLine("Usage: copy-db --from-provider <p> --from <cs> --to-provider <p> --to <cs> [--source-times local|utc] [--allow-azure] [--verify-only]");
            return 3;
        }
        if (!allowAzure && (from + to).Contains("database.windows.net", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("Refusing to touch Azure SQL without --allow-azure.");
            return 3;
        }
        var sourceTimesAreLocal = times switch
        {
            null => fromProvider == DatabaseProvider.SqlServer,
            "local" => true,
            "utc" => false,
            _ => throw new ArgumentException("--source-times must be local or utc"),
        };

        try
        {
            using var source = Create(fromProvider, from);
            using var target = Create(toProvider, to);
            Console.WriteLine($"{(verifyOnly ? "Comparing" : "Copying")} {fromProvider} -> {toProvider} (source times: {(sourceTimesAreLocal ? "local" : "utc")})...");
            var reports = (verifyOnly
                ? DatabaseCopier.CompareAsync(source, target, sourceTimesAreLocal)
                : DatabaseCopier.CopyAsync(source, target, sourceTimesAreLocal)).GetAwaiter().GetResult();
            foreach (var r in reports)
                Console.WriteLine($"{r.Table,-20} source {r.SourceRows,5}  target {r.TargetRows,5}  {(r.Matches ? "OK" : $"MISMATCH {r.SourceHash} / {r.TargetHash}")}");
            return reports.All(r => r.Matches) ? 0 : 1;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"copy-db failed: {e.Message}");
            return 2;
        }
    }

    private static SvoyaIgraDbContext Create(DatabaseProvider provider, string connectionString)
    {
        var options = new DbContextOptionsBuilder<SvoyaIgraDbContext>();
        options.ConfigureDatabaseProvider(provider, connectionString);
        return new SvoyaIgraDbContext(options.Options);
    }
}
