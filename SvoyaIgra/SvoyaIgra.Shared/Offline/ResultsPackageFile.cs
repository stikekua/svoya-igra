using System.IO.Compression;
using System.Text;
using System.Text.Json;
using SvoyaIgra.Shared.GameResults;

namespace SvoyaIgra.Shared.Offline;

/// <summary>The first file of a results package: which game, which package it was played from, when the snapshot was taken.</summary>
public sealed record ResultsManifest(int Format, Guid SessionId, Guid PackageId, string BoardHash, DateTime SnapshotAt)
{
    public const int CurrentFormat = 1;
}

/// <summary>A read results package. Results and Log are null when the game wrote none yet.</summary>
public sealed record ResultsPackage(ResultsManifest Manifest, AwayJournal Journal, GameResultsFile? Results, string? ResultsFileName, string? Log);

/// <summary>
/// The results package (.sgresult) brought home from an away game: a zip with manifest.json, journal.json,
/// the results file (results/&lt;name&gt;.json) and the cockpit log (log.txt).
/// </summary>
public static class ResultsPackageFile
{
    public const string Extension = ".sgresult";
    private const string ManifestEntry = "manifest.json";
    private const string JournalEntry = "journal.json";
    private const string ResultsFolder = "results/";
    private const string LogEntry = "log.txt";

    public static void Write(string path, ResultsManifest manifest, AwayJournal journal, string? resultsPath, string? logPath)
    {
        var temp = path + ".tmp";
        using (var archive = ZipFile.Open(temp, ZipArchiveMode.Create))
        {
            Add(archive, ManifestEntry, JsonSerializer.SerializeToUtf8Bytes(manifest, GameResultsStore.JsonOptions));
            Add(archive, JournalEntry, JsonSerializer.SerializeToUtf8Bytes(journal, GameResultsStore.JsonOptions));
            if (resultsPath != null && File.Exists(resultsPath))
                Add(archive, ResultsFolder + Path.GetFileName(resultsPath), ReadShared(resultsPath));
            if (logPath != null && File.Exists(logPath))
                Add(archive, LogEntry, ReadShared(logPath));
        }
        File.Move(temp, path, overwrite: true);
    }

    public static ResultsPackage Read(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var manifestJson = Text(archive.GetEntry(ManifestEntry) ?? throw new InvalidDataException($"{path}: {ManifestEntry} is missing"));
        using (var doc = JsonDocument.Parse(manifestJson))
        {
            var format = doc.RootElement.TryGetProperty("format", out var f) ? f.GetInt32() : 0;
            if (format > ResultsManifest.CurrentFormat)
                throw new InvalidDataException($"{path} has results package format {format}; this version reads up to {ResultsManifest.CurrentFormat}");
        }
        var manifest = JsonSerializer.Deserialize<ResultsManifest>(manifestJson, GameResultsStore.JsonOptions)!;
        var journal = JsonSerializer.Deserialize<AwayJournal>(
            Text(archive.GetEntry(JournalEntry) ?? throw new InvalidDataException($"{path}: {JournalEntry} is missing")),
            GameResultsStore.JsonOptions)!;
        var resultsEntry = archive.Entries.FirstOrDefault(e => e.FullName.StartsWith(ResultsFolder) && e.FullName.EndsWith(".json"));
        GameResultsFile? results = null;
        if (resultsEntry != null)
        {
            results = JsonSerializer.Deserialize<GameResultsFile>(Text(resultsEntry), GameResultsStore.JsonOptions);
            if (results?.Format > GameResultsFile.CurrentFormat)
                throw new InvalidDataException($"{path} has results format {results.Format}; this version reads up to {GameResultsFile.CurrentFormat}");
        }
        var log = archive.GetEntry(LogEntry) is { } logEntry ? Text(logEntry) : null;
        return new ResultsPackage(manifest, journal, results, resultsEntry?.Name, log);
    }

    /// <summary>
    /// Puts the package's results file and log into the results folder. If that folder already has a results file of
    /// the session, the one with more events keeps its normal name and the other is kept beside it with ".home" or
    /// ".away" before ".json"; nothing is deleted. Returns the path of the file that won (null without results).
    /// </summary>
    public static string? PlaceResults(ResultsPackage package, string resultsFolder)
    {
        if (package.Results == null) return null;
        Directory.CreateDirectory(resultsFolder);
        var away = package.Results;
        var existingPath = Directory.EnumerateFiles(resultsFolder, $"*_{away.SessionId}.json")
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        var existing = existingPath == null ? null : GameResultsStore.Load(existingPath);

        string winner;
        if (existing != null && existing.Events.Count > away.Events.Count)
        {
            var awayPath = Path.Combine(resultsFolder, GameResultsStore.FileName(away)[..^".json".Length] + ".away.json");
            File.WriteAllText(awayPath, JsonSerializer.Serialize(away, GameResultsStore.JsonOptions));
            winner = existingPath!;
        }
        else
        {
            if (existingPath != null)
                File.Move(existingPath, existingPath[..^".json".Length] + ".home.json", overwrite: true);
            winner = GameResultsStore.Save(resultsFolder, away);
        }
        if (package.Log != null)
        {
            var logPath = Path.Combine(resultsFolder, GameResultsStore.LogFileName(away));
            if (File.Exists(logPath) && File.ReadAllText(logPath) != package.Log)
                logPath = logPath[..^".log.txt".Length] + ".away.log.txt";
            File.WriteAllText(logPath, package.Log);
        }
        return winner;
    }

    private static void Add(ZipArchive archive, string name, byte[] bytes)
    {
        using var stream = archive.CreateEntry(name).Open();
        stream.Write(bytes);
    }

    /// <summary>The game may still be appending to the log or rewriting the results file.</summary>
    private static byte[] ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static string Text(ZipArchiveEntry entry)
    {
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
