using System.IO.Compression;
using SvoyaIgra.Shared.Offline;

namespace SvoyaIgra.Tests;

/// <summary>The game package (.sgpack) and the board hash; no database involved.</summary>
public sealed class GamePackageTests : IDisposable
{
    private const string MediaId = "0f8fad5b-d9cb-469f-a165-70867728950e";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"svoyaigra-package-{Guid.NewGuid():N}");
    private readonly Guid _packageId = Guid.NewGuid();
    private readonly Guid _sessionId = Guid.NewGuid();

    public GamePackageTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private static PackageCell Cell(int round, int topicOrder, int level, int? questionId = 10, string media = MultimediaEmpty,
        int special = 0, int? catPrice = null, string? textOverride = null, string? answerOverride = null, bool isChosen = false,
        DateTime? playedAt = null, string? sourceTopic = null) =>
        new(round, topicOrder, level, 7, "Topic", sourceTopic, questionId, "Bank text", "Bank answer", textOverride, answerOverride,
            1, media, special, catPrice, isChosen, playedAt);

    private const string MultimediaEmpty = "00000000-0000-0000-0000-000000000000";

    private static PackageGame SampleGame() => new("Host", [
            new PackageTeam(0, "Red", ["Anna", "Boris"]),
            new PackageTeam(1, "Green", []),
        ], [
            Cell(1, 1, 1, media: MediaId),
            Cell(1, 1, 2, questionId: 11, special: 1, catPrice: 100, sourceTopic: "Cat source"),
            Cell(1, 1, 3, questionId: 12, textOverride: "Patched", answerOverride: "Patched answer"),
        ]);

    private string MediaFile(string name, string content)
    {
        var path = Path.Combine(_folder, "src-" + Guid.NewGuid().ToString("N") + Path.GetExtension(name));
        File.WriteAllText(path, content);
        return path;
    }

    private string WriteSample(PackageGame? game = null, IReadOnlyList<PackageMediaFile>? media = null)
    {
        var path = Path.Combine(_folder, "game.sgpack");
        GamePackageFile.Write(path, _packageId, _sessionId, "Friday", "ru", "1.0", game ?? SampleGame(), media ?? [
            new PackageMediaFile(MediaId, "Question", "a b ü.jpg", MediaFile("a.jpg", "question picture")),
            new PackageMediaFile(MediaId, "Answer", "ans.png", MediaFile("b.png", "answer picture")),
        ]);
        return path;
    }

    private static void AssertSameGame(PackageGame expected, PackageGame actual)
    {
        Assert.Equal(expected.HostName, actual.HostName);
        Assert.Equal(expected.Teams.Select(t => $"{t.Index}:{t.Name}:{string.Join("|", t.Members)}"),
            actual.Teams.Select(t => $"{t.Index}:{t.Name}:{string.Join("|", t.Members)}"));
        Assert.Equal(expected.Cells, actual.Cells);
    }

    /// <summary>Rewrites one zip entry with other bytes (keeps the manifest as it was).</summary>
    private static void Tamper(string zip, string entryName, string content)
    {
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Update);
        archive.GetEntry(entryName)!.Delete();
        using var writer = new StreamWriter(archive.CreateEntry(entryName).Open());
        writer.Write(content);
    }

    [Fact]
    public void Round_trip_keeps_the_game_and_the_media()
    {
        var path = WriteSample();

        var (manifest, game) = GamePackageFile.Open(path);

        AssertSameGame(SampleGame(), game);
        Assert.Equal(PackageManifest.CurrentFormat, manifest.Format);
        Assert.Equal((_packageId, _sessionId, "Friday", "ru"), (manifest.PackageId, manifest.SessionId, manifest.Name, manifest.Lang));
        Assert.Equal(BoardHash.Compute(SampleGame().Cells), manifest.BoardHash);
        Assert.Equal(3, manifest.Files.Count); // game.json and two media files; the manifest does not list itself

        var gameFolder = Path.Combine(_folder, "game");
        var mediaRoot = Path.Combine(_folder, "media");
        GamePackageFile.Extract(path, gameFolder, mediaRoot);

        Assert.Equal("question picture", File.ReadAllText(Path.Combine(mediaRoot, MediaId, "Question", "a b ü.jpg")));
        Assert.Equal("answer picture", File.ReadAllText(Path.Combine(mediaRoot, MediaId, "Answer", "ans.png")));
        Assert.True(File.Exists(Path.Combine(gameFolder, "manifest.json")));
        Assert.True(File.Exists(Path.Combine(gameFolder, "game.json")));
    }

    [Fact]
    public void A_left_over_temp_file_does_not_block_a_new_package()
    {
        var path = Path.Combine(_folder, "game.sgpack");
        File.WriteAllText(path + ".tmp", "a write that failed half way");

        WriteSample();

        Assert.Equal(_packageId, GamePackageFile.Open(path).Manifest.PackageId);
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void Two_cells_with_one_multimedia_id_store_it_once()
    {
        var game = SampleGame() with { Cells = [Cell(1, 1, 1, media: MediaId), Cell(1, 1, 2, media: MediaId)] };
        var file = MediaFile("x.jpg", "same");
        var path = WriteSample(game, [
            new PackageMediaFile(MediaId, "Question", "x.jpg", file),
            new PackageMediaFile(MediaId.ToUpperInvariant(), "Question", "x.jpg", file),
        ]);

        var (manifest, _) = GamePackageFile.Open(path);

        Assert.Single(manifest.Files, f => f.Path.StartsWith("media/"));
    }

    [Fact]
    public void A_changed_file_is_refused()
    {
        var path = WriteSample();
        Tamper(path, $"media/{MediaId}/Question/a b ü.jpg", "another picture");

        var error = Assert.Throws<InvalidDataException>(() => GamePackageFile.Open(path));

        Assert.Contains("a b ü.jpg", error.Message);
    }

    [Fact]
    public void An_extra_or_missing_file_is_refused()
    {
        var extra = WriteSample();
        using (var archive = ZipFile.Open(extra, ZipArchiveMode.Update))
        using (var writer = new StreamWriter(archive.CreateEntry("media/extra.txt").Open()))
            writer.Write("not listed");
        Assert.Contains("extra.txt", Assert.Throws<InvalidDataException>(() => GamePackageFile.Open(extra)).Message);

        var missing = WriteSample();
        using (var archive = ZipFile.Open(missing, ZipArchiveMode.Update))
            archive.GetEntry($"media/{MediaId}/Answer/ans.png")!.Delete();
        Assert.Contains("ans.png", Assert.Throws<InvalidDataException>(() => GamePackageFile.Open(missing)).Message);
    }

    [Fact]
    public void A_newer_format_is_refused()
    {
        var path = WriteSample();
        string manifest;
        using (var archive = ZipFile.OpenRead(path))
        using (var reader = new StreamReader(archive.GetEntry("manifest.json")!.Open()))
            manifest = reader.ReadToEnd();
        Tamper(path, "manifest.json", manifest.Replace("\"format\": 1", "\"format\": 2"));

        Assert.Contains("format 2", Assert.Throws<InvalidDataException>(() => GamePackageFile.Open(path)).Message);
    }

    [Fact]
    public void Extract_does_not_rewrite_an_equal_file()
    {
        var path = WriteSample();
        var mediaRoot = Path.Combine(_folder, "media");
        GamePackageFile.Extract(path, Path.Combine(_folder, "game"), mediaRoot);
        var file = Path.Combine(mediaRoot, MediaId, "Question", "a b ü.jpg");
        var old = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, old);

        GamePackageFile.Extract(path, Path.Combine(_folder, "game"), mediaRoot);

        Assert.Equal(old, File.GetLastWriteTimeUtc(file));
    }

    [Fact]
    public void Board_hash_ignores_patches_and_played_but_not_the_board()
    {
        var cells = SampleGame().Cells.ToList();
        var hash = BoardHash.Compute(cells);

        Assert.Equal(hash, BoardHash.Compute(cells.AsEnumerable().Reverse()));
        Assert.Equal(hash, BoardHash.Compute(cells.Select(c => c with { TextOverride = "x", AnswerOverride = "y", PlayedAt = DateTime.UtcNow })));

        Assert.NotEqual(hash, BoardHash.Compute(cells.Select((c, i) => i == 0 ? c with { QuestionId = 99 } : c)));
        Assert.NotEqual(hash, BoardHash.Compute(cells.Select((c, i) => i == 0 ? c with { Special = 2 } : c)));
        Assert.NotEqual(hash, BoardHash.Compute(cells.Select((c, i) => i == 1 ? c with { CatPrice = 200 } : c)));
        Assert.NotEqual(hash, BoardHash.Compute(cells.Select((c, i) => i == 0 ? c with { IsChosen = true } : c)));
    }
}
