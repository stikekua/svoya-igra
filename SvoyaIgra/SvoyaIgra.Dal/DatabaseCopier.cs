using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;

namespace SvoyaIgra.Dal;

/// <summary>
/// Copies the whole database (authors, topics, questions, game sessions and their results) between providers,
/// keeping Ids, then checks that every table has the same rows on both sides.
/// The target must be migrated and empty.
/// </summary>
public static class DatabaseCopier
{
    public sealed record TableReport(string Table, int SourceRows, int TargetRows, string SourceHash, string TargetHash)
    {
        public bool Matches => SourceRows == TargetRows && SourceHash == TargetHash;
    }

    /// <param name="sourceTimesAreLocal">
    /// SQL Server stores GameSessions.CreatedAt without a time zone. Games created before
    /// 2026-10-28 used local time; pass true to convert them to UTC (PostgreSQL requires UTC).
    /// </param>
    public static async Task<IReadOnlyList<TableReport>> CopyAsync(
        SvoyaIgraDbContext source, SvoyaIgraDbContext target, bool sourceTimesAreLocal)
    {
        if (await target.Set<Author>().AnyAsync() || await target.Set<Topic>().AnyAsync() ||
            await target.Set<Question>().AnyAsync() || await target.Set<GameSession>().AnyAsync())
            throw new InvalidOperationException("The target database is not empty; copy into a freshly migrated database.");

        var authors = await source.Set<Author>().AsNoTracking().OrderBy(x => x.Id).ToListAsync();
        var topics = await source.Set<Topic>().AsNoTracking().OrderBy(x => x.Id).ToListAsync();
        var questions = await source.Set<Question>().AsNoTracking().OrderBy(x => x.Id).ToListAsync();
        var games = await source.Set<GameSession>().AsNoTracking().OrderBy(x => x.Id).ToListAsync();
        var players = await source.Set<GameSessionPlayer>().AsNoTracking().ToListAsync();
        var scoreEvents = await source.Set<GameScoreEvent>().AsNoTracking().ToListAsync();

        foreach (var game in games) game.CreatedAt = ToUtc(game.CreatedAt, sourceTimesAreLocal);
        // Score events were always written in UTC (results files), whatever the source stores.
        foreach (var e in scoreEvents) e.At = ToUtc(e.At, unspecifiedIsLocal: false);

        var isSqlServer = target.Database.IsSqlServer();
        await using var transaction = await target.Database.BeginTransactionAsync();
        await InsertKeepingIds(target, authors, IdentityTable.Author, isSqlServer);
        await InsertKeepingIds(target, topics, IdentityTable.Topic, isSqlServer);
        await InsertKeepingIds(target, questions, IdentityTable.Question, isSqlServer);
        target.AddRange(games);
        target.AddRange(players);
        target.AddRange(scoreEvents);
        await target.SaveChangesAsync(); // Guid and composite keys: nothing to keep
        if (!isSqlServer)
        {
            // Explicit Ids do not move PostgreSQL identity sequences; the next insert would collide.
            foreach (var table in Enum.GetValues<IdentityTable>())
                await target.Database.ExecuteSqlRawAsync(PostgreSqlResetSequence(table));
        }
        await transaction.CommitAsync();
        target.ChangeTracker.Clear();

        return await CompareAsync(source, target, sourceTimesAreLocal);
    }

    /// <summary>Row counts and a hash over all rows of every table, on both sides.</summary>
    public static async Task<IReadOnlyList<TableReport>> CompareAsync(
        SvoyaIgraDbContext source, SvoyaIgraDbContext target, bool sourceTimesAreLocal)
    {
        var reports = new List<TableReport>();
        async Task Table<T>(string name, Func<T, string> row) where T : class
        {
            var s = await source.Set<T>().AsNoTracking().ToListAsync();
            var t = await target.Set<T>().AsNoTracking().ToListAsync();
            reports.Add(new TableReport(name, s.Count, t.Count, Hash(s.Select(row)), Hash(t.Select(row))));
        }

        await Table<Author>("QBank.Author", x => $"{x.Id}|{x.Name}");
        await Table<Topic>("QBank.Topic", x => $"{x.Id}|{x.Name}|{x.Lang}|{(int)x.Difficulty}");
        await Table<Question>("QBank.Question", x =>
            $"{x.Id}|{x.TopicId}|{x.AuthorId}|{(int)x.Type}|{(int)x.Difficulty}|{x.MultimediaId}|{x.Text}|{x.Answer}");
        // PostgreSQL keeps microseconds, SQL Server datetime2 keeps 100 ns: compare at microsecond precision.
        await Table<GameSession>("Game.GameSessions", x =>
            $"{x.Id}|{TruncateToMicroseconds(ToUtc(x.CreatedAt, sourceTimesAreLocal)):O}|{x.ParametersConfig}|{x.TopicsConfig}");
        await Table<GameSessionPlayer>("Game.GameSessionPlayers", x => $"{x.SessionId}|{x.Index}|{x.Name}|{x.Color}");
        await Table<GameScoreEvent>("Game.GameScoreEvents", x =>
            $"{x.SessionId}|{x.Seq}|{TruncateToMicroseconds(ToUtc(x.At, false)):O}|{(int)x.Kind}|{x.Round}|{x.Player}|{x.Delta}|{x.ScoreAfter}|{x.Topic}|{x.Price}|{x.QuestionType}|{x.Special}");
        return reports;
    }

    private enum IdentityTable { Author, Topic, Question }

    // Fixed SQL per table (no string building), so nothing outside this class reaches raw SQL.
    private static string SqlServerIdentityInsert(IdentityTable table, bool on) => (table, on) switch
    {
        (IdentityTable.Author, true) => "SET IDENTITY_INSERT [QBank].[Author] ON",
        (IdentityTable.Author, false) => "SET IDENTITY_INSERT [QBank].[Author] OFF",
        (IdentityTable.Topic, true) => "SET IDENTITY_INSERT [QBank].[Topic] ON",
        (IdentityTable.Topic, false) => "SET IDENTITY_INSERT [QBank].[Topic] OFF",
        (IdentityTable.Question, true) => "SET IDENTITY_INSERT [QBank].[Question] ON",
        _ => "SET IDENTITY_INSERT [QBank].[Question] OFF",
    };

    private static string PostgreSqlResetSequence(IdentityTable table) => table switch
    {
        IdentityTable.Author => "SELECT setval(pg_get_serial_sequence('\"QBank\".\"Author\"', 'Id'), COALESCE(MAX(\"Id\"), 1), MAX(\"Id\") IS NOT NULL) FROM \"QBank\".\"Author\"",
        IdentityTable.Topic => "SELECT setval(pg_get_serial_sequence('\"QBank\".\"Topic\"', 'Id'), COALESCE(MAX(\"Id\"), 1), MAX(\"Id\") IS NOT NULL) FROM \"QBank\".\"Topic\"",
        _ => "SELECT setval(pg_get_serial_sequence('\"QBank\".\"Question\"', 'Id'), COALESCE(MAX(\"Id\"), 1), MAX(\"Id\") IS NOT NULL) FROM \"QBank\".\"Question\"",
    };

    private static async Task InsertKeepingIds<T>(SvoyaIgraDbContext db, List<T> rows, IdentityTable table, bool isSqlServer) where T : class
    {
        if (rows.Count == 0) return;
        db.AddRange(rows);
        if (isSqlServer)
        {
            // SQL Server refuses explicit identity values unless IDENTITY_INSERT is on for that table, in this session.
            await db.Database.ExecuteSqlRawAsync(SqlServerIdentityInsert(table, on: true));
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync(SqlServerIdentityInsert(table, on: false));
        }
        else
        {
            await db.SaveChangesAsync();
        }
    }

    private static DateTime ToUtc(DateTime value, bool unspecifiedIsLocal) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ when unspecifiedIsLocal => DateTime.SpecifyKind(value, DateTimeKind.Local).ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    private static DateTime TruncateToMicroseconds(DateTime value) =>
        new(value.Ticks - value.Ticks % 10, value.Kind);

    private static string Hash(IEnumerable<string> rows) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", rows.Order(StringComparer.Ordinal)))))[..16];
}
