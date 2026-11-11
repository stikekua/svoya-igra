using System.Text.Json;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Shared.GameResults;
using SvoyaIgra.Shared.Offline;

namespace SvoyaIgra.Dal.Offline;

/// <summary>Offline mode of the Game: no database; games come from packages unpacked into <see cref="Folder"/>.</summary>
public sealed class OfflineOptions
{
    public const string Section = "Offline";

    public bool Enabled { get; set; }
    public string Folder { get; set; } = @"C:\SvoyaIgra\Offline";
}

/// <summary>
/// The games unpacked on this PC: &lt;Folder&gt;/&lt;SessionId&gt;/ with the package's manifest.json and game.json and the
/// away journal. Journal writes are serialized: the game writes from async-void handlers.
/// </summary>
public sealed class OfflineGames(OfflineOptions options)
{
    internal readonly object Gate = new();

    public string Folder => options.Folder;

    public string GameFolder(Guid sessionId) => Path.Combine(options.Folder, sessionId.ToString());

    public string JournalPath(Guid sessionId) => Path.Combine(GameFolder(sessionId), AwayJournalStore.FileName);

    /// <summary>
    /// Checks and unpacks a package; media go into <paramref name="mediaRoot"/>. Reopening the same package keeps the
    /// journal. Another package of the same game replaces the journal before the start and is refused after it.
    /// </summary>
    public Guid OpenPackage(string packagePath, string mediaRoot)
    {
        var (manifest, _) = GamePackageFile.Open(packagePath);
        var id = manifest.SessionId;
        lock (Gate)
        {
            var journalPath = JournalPath(id);
            var keep = false;
            if (File.Exists(journalPath))
            {
                var journal = AwayJournalStore.Load(journalPath);
                if (journal.PackageId == manifest.PackageId) keep = true;
                else if (journal.StartedAt != null)
                    throw new SetupLockedException("This game already started here with another package: finish it with that package.");
            }
            GamePackageFile.Extract(packagePath, GameFolder(id), mediaRoot);
            if (!keep) AwayJournalStore.Save(journalPath, new AwayJournal { SessionId = id, PackageId = manifest.PackageId });
        }
        return id;
    }

    /// <summary>Every unpacked game, newest package first.</summary>
    public IReadOnlyList<Guid> Games()
    {
        if (!Directory.Exists(options.Folder)) return [];
        return Directory.EnumerateDirectories(options.Folder)
            .Where(d => File.Exists(Path.Combine(d, GamePackageFile.ManifestEntry)) && File.Exists(Path.Combine(d, AwayJournalStore.FileName)))
            .Select(d => Guid.TryParse(Path.GetFileName(d), out var g) ? g : Guid.Empty)
            .Where(g => g != Guid.Empty)
            .OrderByDescending(g => Manifest(g).BuiltAt)
            .ToList();
    }

    public bool Has(Guid sessionId) => File.Exists(Path.Combine(GameFolder(sessionId), GamePackageFile.ManifestEntry));

    public PackageManifest Manifest(Guid sessionId) =>
        Read<PackageManifest>(Path.Combine(GameFolder(sessionId), GamePackageFile.ManifestEntry));

    public PackageGame Game(Guid sessionId) => Read<PackageGame>(Path.Combine(GameFolder(sessionId), GamePackageFile.GameEntry));

    public AwayJournal Journal(Guid sessionId)
    {
        lock (Gate) return AwayJournalStore.Load(JournalPath(sessionId));
    }

    /// <summary>Loads, changes and saves the journal of a game as one step.</summary>
    public void Change(Guid sessionId, Action<AwayJournal> change)
    {
        lock (Gate)
        {
            var journal = AwayJournalStore.Load(JournalPath(sessionId));
            change(journal);
            AwayJournalStore.Save(JournalPath(sessionId), journal);
        }
    }

    /// <summary>The manifest of a results package taken now.</summary>
    public ResultsManifest SnapshotManifest(Guid sessionId)
    {
        var manifest = Manifest(sessionId);
        var journal = Journal(sessionId);
        return new ResultsManifest(ResultsManifest.CurrentFormat, sessionId, journal.PackageId, manifest.BoardHash, DateTime.UtcNow);
    }

    private static T Read<T>(string path) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(path), GameResultsStore.JsonOptions) ?? throw new InvalidDataException($"{path} is empty");
}
