using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Offline;
using SvoyaIgra.Shared.Offline;

namespace SvoyaIgra.Tests;

/// <summary>The away game's session service: the package is the board, the journal is what the database would keep.</summary>
public sealed class OfflineSessionSetupServiceTests : IDisposable
{
    private const string MediaId = "6f9619ff-8b86-d011-b42d-00cf4fc964ff";
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"svoyaigra-offline-{Guid.NewGuid():N}");
    private Guid _sessionId = Guid.NewGuid();
    private readonly OfflineOptions _options;

    public OfflineSessionSetupServiceTests()
    {
        Directory.CreateDirectory(_root);
        _options = new OfflineOptions { Enabled = true, Folder = Path.Combine(_root, "Offline") };
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string MediaRoot => Path.Combine(_root, "Media");

    private static PackageGame Game() => new("Host", [new PackageTeam(0, "Red", ["Anna"]), new PackageTeam(1, "Green", [])],
    [
        new PackageCell(1, 0, 1, 5, "Films", null, 100, "Bank text", "Bank answer", null, null, 2, MediaId, 0, null, false, null),
        new PackageCell(1, 0, 2, 5, "Films", "Cars", 101, "Cat text", "Cat answer", "Patched at home", null, 1, "00000000-0000-0000-0000-000000000000", 1, 100, false, null),
        new PackageCell(4, 0, 6, 9, "Final topic", null, 300, "Final text", "Final answer", null, null, 1, "00000000-0000-0000-0000-000000000000", 0, null, true, null),
    ]);

    private string Package(Guid? packageId = null, PackageGame? game = null)
    {
        var media = Path.Combine(_root, $"src-{Guid.NewGuid():N}.jpg");
        File.WriteAllText(media, "picture");
        var path = Path.Combine(_root, $"{Guid.NewGuid():N}.sgpack");
        GamePackageFile.Write(path, packageId ?? Guid.NewGuid(), _sessionId, "Friday", "ru", "1.0", game ?? Game(),
            [new PackageMediaFile(MediaId, "Question", "pic.jpg", media)]);
        return path;
    }

    private (OfflineGames Games, OfflineSessionSetupService Service) New()
    {
        var games = new OfflineGames(_options);
        return (games, new OfflineSessionSetupService(games));
    }

    [Fact]
    public async Task Open_package_lists_the_game_with_its_board()
    {
        var (games, service) = New();

        var id = games.OpenPackage(Package(), MediaRoot);

        Assert.Equal(_sessionId, id);
        var session = Assert.Single(await service.GetSessionsAsync());
        Assert.Equal(("Friday", "ru", SessionStatus.Prepared, "Host"), (session.Name, session.Lang, session.Status, session.Host?.Name));
        Assert.Equal(["Red", "Green"], session.Teams.Select(t => t.Name));
        Assert.Equal(["Anna"], session.Teams[0].Members.Select(m => m.Name));
        Assert.NotNull(session.AwayPackageId);
        var board = await service.GetBoardAsync(id);
        Assert.Equal(3, board.Count);
        var cat = board.Single(c => c.Key == new CellKey(1, 0, 2));
        Assert.Equal(("Films", "Cars", SpecialKind.Cat, 100, "Patched at home", 101), (cat.TopicName, cat.SourceTopicName, cat.Special, cat.CatPrice, cat.TextOverride, cat.Question!.Id));
        var picture = board.Single(c => c.Key == new CellKey(1, 0, 1));
        Assert.Equal(("Bank text", "Bank answer", MediaId), (picture.Question!.Text, picture.Question.Answer, picture.Question.MultimediaId));
        Assert.Equal(2, (int)picture.Question.Type);
        Assert.True(board.Single(c => c.Key.IsFinal).IsChosen);
        Assert.Equal("picture", File.ReadAllText(Path.Combine(MediaRoot, MediaId, "Question", "pic.jpg")));
        Assert.Empty(await service.CheckAsync(id));
    }

    [Fact]
    public async Task Writes_go_to_the_journal_and_survive_a_restart()
    {
        var (games, service) = New();
        var id = games.OpenPackage(Package(), MediaRoot);

        await service.MarkStartedAsync(id);
        await service.MarkPlayedAsync(id, new CellKey(1, 0, 1));
        await service.AddNoteAsync(id, "Loud room", new CellKey(1, 0, 1), 100);
        await service.SetOverrideAsync(id, new CellKey(4, 0, 6), "Fixed final", " ");
        await service.RenameTeamAsync(id, 0, "Lions");

        var (_, again) = New();
        var session = (await again.GetSessionAsync(id))!;
        Assert.Equal(SessionStatus.Playing, session.Status);
        Assert.Equal("Lions", session.Teams[0].Name);
        var board = await again.GetBoardAsync(id);
        Assert.NotNull(board.Single(c => c.Key == new CellKey(1, 0, 1)).PlayedAt);
        Assert.Equal("Fixed final", board.Single(c => c.Key.IsFinal).TextOverride);
        Assert.Null(board.Single(c => c.Key.IsFinal).AnswerOverride);
        var notes = await again.GetNotesAsync(id);
        Assert.Equal(["Loud room", "Final · Final topic: text patched"], notes.Select(n => n.Text));
        Assert.Equal([NoteKind.Host, NoteKind.Auto], notes.Select(n => n.Kind));
        Assert.Equal([1, 2], notes.Select(n => n.Seq));
        Assert.Equal(2, (await again.GetQuestionNotesAsync(300)).Count + (await again.GetQuestionNotesAsync(100)).Count);

        await again.MarkFinishedAsync(id);
        Assert.Equal(SessionStatus.Played, (await again.GetSessionAsync(id))!.Status);
    }

    [Fact]
    public async Task A_patch_on_a_played_cell_is_refused()
    {
        var (games, service) = New();
        var id = games.OpenPackage(Package(), MediaRoot);
        await service.MarkPlayedAsync(id, new CellKey(1, 0, 1));

        await Assert.ThrowsAsync<SetupLockedException>(() => service.SetOverrideAsync(id, new CellKey(1, 0, 1), "x", null));
    }

    [Fact]
    public async Task Preparation_methods_are_refused_away()
    {
        var (games, service) = New();
        var id = games.OpenPackage(Package(), MediaRoot);

        await Assert.ThrowsAsync<SetupLockedException>(() => service.FillRandomAsync(id, onlyEmpty: true));
        await Assert.ThrowsAsync<SetupLockedException>(() => service.ReplaceQuestionAsync(id, new CellKey(1, 0, 1), 5));
        await Assert.ThrowsAsync<SetupLockedException>(() => service.CreateSessionAsync("ru", null));
        await Assert.ThrowsAsync<SetupLockedException>(() => service.SetSpecialAsync(id, new CellKey(1, 0, 1), SpecialKind.Auction));
        await Assert.ThrowsAsync<SetupLockedException>(() => service.SetTeamCountAsync(id, 3));
    }

    [Fact]
    public async Task Reopening_the_same_package_keeps_the_journal()
    {
        var (games, service) = New();
        var package = Package();
        var id = games.OpenPackage(package, MediaRoot);
        await service.MarkStartedAsync(id);
        await service.AddNoteAsync(id, "kept");

        games.OpenPackage(package, MediaRoot);

        Assert.Equal(SessionStatus.Playing, (await service.GetSessionAsync(id))!.Status);
        Assert.Single(await service.GetNotesAsync(id));
    }

    [Fact]
    public async Task A_new_package_for_a_started_game_is_refused()
    {
        var (games, service) = New();
        var id = games.OpenPackage(Package(), MediaRoot);
        await service.MarkStartedAsync(id);
        var before = File.ReadAllText(games.JournalPath(id));

        Assert.Throws<SetupLockedException>(() => games.OpenPackage(Package(), MediaRoot));

        Assert.Equal(before, File.ReadAllText(games.JournalPath(id)));
    }

    [Fact]
    public async Task A_new_package_before_the_start_replaces_the_journal()
    {
        var (games, service) = New();
        var id = games.OpenPackage(Package(), MediaRoot);
        await service.AddNoteAsync(id, "old package");
        var newer = Guid.NewGuid();

        games.OpenPackage(Package(newer), MediaRoot);

        Assert.Empty(await service.GetNotesAsync(id));
        Assert.Equal(newer, (await service.GetSessionAsync(id))!.AwayPackageId);
        Assert.Equal(newer, games.SnapshotManifest(id).PackageId);
    }

    [Theory]
    [InlineData("manifest.json", "")]
    [InlineData("game.json", "{ \"hostName\": \"Ho")]
    [InlineData("journal.json", "\0\0\0\0")]
    public async Task One_damaged_game_does_not_block_the_others(string file, string content)
    {
        var (games, service) = New();
        var package = Package();
        var damaged = games.OpenPackage(package, MediaRoot);
        await service.AddNoteAsync(damaged, "before");
        File.WriteAllText(Path.Combine(games.GameFolder(damaged), file), content);

        _sessionId = Guid.NewGuid();
        var other = games.OpenPackage(Package(), MediaRoot);

        var sessions = await service.GetSessionsAsync();
        Assert.Equal(2, sessions.Count);
        Assert.Equal("Friday", sessions.Single(s => s.Id == other).Name);
        Assert.StartsWith("Damaged", sessions.Single(s => s.Id == damaged).Name);
        await Assert.ThrowsAsync<SetupRuleException>(() => service.GetSessionAsync(damaged));
        await service.GetQuestionNotesAsync(100);

        games.OpenPackage(package, MediaRoot); // its package again repairs it

        Assert.Equal("Friday", (await service.GetSessionAsync(damaged))!.Name);
        var note = Assert.Single(await service.GetNotesAsync(damaged)).Text;
        if (file == "journal.json") Assert.Contains("damaged", note);
        else Assert.Equal("before", note);
        Assert.Equal(file == "journal.json" ? 1 : 0, Directory.GetFiles(games.GameFolder(damaged), "journal.json.damaged-*").Length);
        Assert.Empty(Directory.GetFiles(_root, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_patch_cannot_break_a_choice_question()
    {
        var (games, service) = New();
        var game = Game() with { Cells = [Game().Cells[0] with { BankText = "Река?\nA) Нил\nB) Обь\nC) Лена", BankAnswer = "Нил", QuestionType = 6 }] };
        games.OpenPackage(Package(game: game), MediaRoot);
        var key = new CellKey(1, 0, 1);

        await Assert.ThrowsAsync<SetupRuleException>(() => service.SetOverrideAsync(_sessionId, key, "Река?", null));
        await Assert.ThrowsAsync<SetupRuleException>(() => service.SetOverrideAsync(_sessionId, key, null, "Волга"));
        await service.SetOverrideAsync(_sessionId, key, null, "Обь");
        Assert.Equal("Обь", (await service.GetBoardAsync(_sessionId)).Single().AnswerOverride);
    }
}
