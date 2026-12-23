using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using SvoyaIgra.Shared.GameResults;

namespace SvoyaIgra.Shared.Offline;

/// <summary>
/// The game package (.sgpack): a zip with manifest.json, game.json and media/&lt;id&gt;/&lt;Question|Answer&gt;/&lt;file&gt;.
/// Opening checks the format and the size and SHA-256 of every file before anything is used.
/// </summary>
public static class GamePackageFile
{
    public const string Extension = ".sgpack";
    public const string ManifestEntry = "manifest.json";
    public const string GameEntry = "game.json";

    public static PackageManifest Write(string path, Guid packageId, Guid sessionId, string? name, string lang, string gameVersion,
        PackageGame game, IReadOnlyList<PackageMediaFile> media)
    {
        var temp = path + ".tmp";
        var files = new List<PackageFileEntry>();
        PackageManifest manifest;
        File.Delete(temp); // a write that failed before
        try
        {
        using (var archive = ZipFile.Open(temp, ZipArchiveMode.Create))
        {
            files.Add(AddBytes(archive, GameEntry, JsonSerializer.SerializeToUtf8Bytes(game, GameResultsStore.JsonOptions)));
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in media)
            {
                var entry = $"media/{m.MultimediaId.Trim().ToLowerInvariant()}/{m.For}/{m.FileName}";
                if (seen.Add(entry)) files.Add(AddBytes(archive, entry, File.ReadAllBytes(m.SourcePath)));
            }
            manifest = new PackageManifest(PackageManifest.CurrentFormat, packageId, sessionId, name, lang, DateTime.UtcNow, gameVersion,
                BoardHash.Compute(game.Cells), files);
            AddBytes(archive, ManifestEntry, JsonSerializer.SerializeToUtf8Bytes(manifest, GameResultsStore.JsonOptions));
        }
        File.Move(temp, path, overwrite: true);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
        return manifest;
    }

    public static (PackageManifest Manifest, PackageGame Game) Open(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var manifest = ReadManifest(archive, path);
        Verify(archive, manifest, path);
        var game = JsonSerializer.Deserialize<PackageGame>(ReadEntry(archive, GameEntry, path), GameResultsStore.JsonOptions)
            ?? throw new InvalidDataException($"{path}: {GameEntry} is empty");
        return (manifest, game);
    }

    /// <summary>Unpacks a verified package: manifest and game into gameFolder, media into mediaRoot (equal files are kept).</summary>
    public static void Extract(string path, string gameFolder, string mediaRoot)
    {
        Open(path);
        Directory.CreateDirectory(gameFolder);
        using var archive = ZipFile.OpenRead(path);
        // The game's own files last: a full disk stops at the media and leaves an unpacked game as it was.
        foreach (var entry in archive.Entries.Where(e => !e.FullName.EndsWith('/')).OrderBy(e => e.FullName is ManifestEntry or GameEntry))
        {
            string target;
            if (entry.FullName is ManifestEntry or GameEntry) target = Path.Combine(gameFolder, entry.FullName);
            else if (entry.FullName.StartsWith("media/")) target = Inside(mediaRoot, entry.FullName["media/".Length..]);
            else continue;
            if (File.Exists(target) && new FileInfo(target).Length == entry.Length && Sha256(File.ReadAllBytes(target)) == Sha256(Bytes(entry)))
                continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var temp = target + ".tmp";
            try
            {
                entry.ExtractToFile(temp, overwrite: true);
                File.Move(temp, target, overwrite: true);
            }
            finally { File.Delete(temp); }
        }
    }

    internal static PackageManifest ReadManifest(ZipArchive archive, string path)
    {
        var json = ReadEntry(archive, ManifestEntry, path);
        using (var doc = JsonDocument.Parse(json))
        {
            var format = doc.RootElement.TryGetProperty("format", out var f) ? f.GetInt32() : 0;
            if (format > PackageManifest.CurrentFormat)
                throw new InvalidDataException($"{path} has package format {format}; this version reads up to {PackageManifest.CurrentFormat}");
        }
        return JsonSerializer.Deserialize<PackageManifest>(json, GameResultsStore.JsonOptions)
            ?? throw new InvalidDataException($"{path}: {ManifestEntry} is empty");
    }

    private static void Verify(ZipArchive archive, PackageManifest manifest, string path)
    {
        var listed = manifest.Files.ToDictionary(f => f.Path);
        foreach (var entry in archive.Entries.Where(e => e.FullName != ManifestEntry && !e.FullName.EndsWith('/')))
        {
            if (!listed.Remove(entry.FullName, out var file))
                throw new InvalidDataException($"{path}: {entry.FullName} is not in the manifest");
            if (entry.Length != file.Size || Sha256(Bytes(entry)) != file.Sha256)
                throw new InvalidDataException($"{path}: {entry.FullName} is damaged (size or SHA-256 differs)");
        }
        if (listed.Count > 0)
            throw new InvalidDataException($"{path}: missing {string.Join(", ", listed.Keys)}");
    }

    private static string Inside(string root, string relative)
    {
        var full = Path.GetFullPath(Path.Combine(root, relative));
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"{relative} points outside the media folder");
        return full;
    }

    private static PackageFileEntry AddBytes(ZipArchive archive, string name, byte[] bytes)
    {
        using (var stream = archive.CreateEntry(name, CompressionLevel.Optimal).Open())
            stream.Write(bytes);
        return new PackageFileEntry(name, bytes.Length, Sha256(bytes));
    }

    internal static byte[] ReadEntry(ZipArchive archive, string name, string path) =>
        Bytes(archive.GetEntry(name) ?? throw new InvalidDataException($"{path}: {name} is missing"));

    private static byte[] Bytes(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    internal static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
