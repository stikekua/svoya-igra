using SvoyaIgra.Shared.GameResults;
using SvoyaIgra.Shared.Offline;
using SvoyaIgra.Tests.Infrastructure;

namespace SvoyaIgra.Tests;

/// <summary>The away journal, the results package (.sgresult) and where its files go at home; no database involved.</summary>
public sealed class AwayJournalTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"svoyaigra-away-{Guid.NewGuid():N}");
    private readonly Guid _sessionId = Guid.NewGuid();
    private readonly Guid _packageId = Guid.NewGuid();
    private static readonly DateTime T = new(2026, 11, 12, 18, 0, 0, DateTimeKind.Utc);
    private readonly Guid _noteId = Guid.NewGuid(), _patchId = Guid.NewGuid();

    public AwayJournalTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private AwayJournal FullJournal() => new()
    {
        SessionId = _sessionId,
        PackageId = _packageId,
        StartedAt = T,
        FinishedAt = T.AddHours(2),
        Played = [new AwayPlayed(1, 2, 3, T.AddMinutes(5))],
        Notes = [new AwayNote(_noteId, T.AddMinutes(6), 0, "Loud room", 1, 2, 3, 42)],
        Patches = [new AwayPatch(_patchId, T.AddMinutes(7), 1, 2, 4, 43, "Fixed typo", null)],
        TeamNames = [new AwayTeamName(0, "Lions")],
    };

    private static string Describe(AwayJournal j) =>
        $"{j.Format}|{j.SessionId}|{j.PackageId}|{j.StartedAt:O}|{j.FinishedAt:O}|{string.Join(",", j.Played)}|{string.Join(",", j.Notes)}|" +
        $"{string.Join(",", j.Patches)}|{string.Join(",", j.TeamNames)}";

    private ResultsManifest Manifest() => new(ResultsManifest.CurrentFormat, _sessionId, _packageId, "hash", T.AddHours(3));

    private GameResultsFile Results(int questions)
    {
        var results = ResultsSamples.Game(_sessionId, questions);
        results.StartedAt = T;
        return results;
    }

    [Fact]
    public void Journal_round_trip()
    {
        var path = Path.Combine(_folder, "journal.json");

        AwayJournalStore.Save(path, FullJournal());

        Assert.Equal(Describe(FullJournal() with { }), Describe(AwayJournalStore.Load(path)));
    }

    [Fact]
    public void A_crash_mid_write_keeps_the_previous_journal()
    {
        var path = Path.Combine(_folder, "journal.json");
        AwayJournalStore.Save(path, FullJournal());
        File.WriteAllText(path + ".tmp", "{ \"sessionId\": "); // the write that never finished

        Assert.Equal(_sessionId, AwayJournalStore.Load(path).SessionId);
        var next = FullJournal();
        next.TeamNames = [new AwayTeamName(0, "Tigers")];
        AwayJournalStore.Save(path, next);
        Assert.Equal("Tigers", AwayJournalStore.Load(path).TeamNames.Single().Name);
    }

    [Fact]
    public void Results_package_round_trip()
    {
        var resultsPath = GameResultsStore.Save(Path.Combine(_folder, "src"), Results(3));
        var logPath = Path.Combine(_folder, "src", "game.log.txt");
        File.WriteAllText(logPath, "18:00:01  [Anna]  +100");
        var full = Path.Combine(_folder, "full.sgresult");
        var bare = Path.Combine(_folder, "bare.sgresult");

        ResultsPackageFile.Write(full, Manifest(), FullJournal(), resultsPath, logPath);
        ResultsPackageFile.Write(bare, Manifest(), FullJournal(), null, null);

        var read = ResultsPackageFile.Read(full);
        Assert.Equal(Manifest(), read.Manifest);
        Assert.Equal(Describe(FullJournal()), Describe(read.Journal));
        Assert.Equal(Results(3).Events.Count, read.Results!.Events.Count);
        Assert.Equal(Path.GetFileName(resultsPath), read.ResultsFileName);
        Assert.Equal("18:00:01  [Anna]  +100", read.Log);

        var empty = ResultsPackageFile.Read(bare);
        Assert.Null(empty.Results);
        Assert.Null(empty.Log);
    }

    [Fact]
    public void A_left_over_temp_file_does_not_block_a_new_results_package()
    {
        var path = Path.Combine(_folder, "again.sgresult");
        File.WriteAllText(path + ".tmp", "a write that failed half way");

        ResultsPackageFile.Write(path, Manifest(), FullJournal(), null, null);

        Assert.Equal(_sessionId, ResultsPackageFile.Read(path).Manifest.SessionId);
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void A_newer_results_package_is_refused()
    {
        var path = Path.Combine(_folder, "new.sgresult");
        ResultsPackageFile.Write(path, Manifest() with { Format = 2 }, FullJournal(), null, null);

        Assert.Contains("format 2", Assert.Throws<InvalidDataException>(() => ResultsPackageFile.Read(path)).Message);
    }

    private ResultsPackage Package(int questions) =>
        new(Manifest(), FullJournal(), Results(questions), GameResultsStore.FileName(Results(questions)), "log line");

    [Fact]
    public void PlaceResults_into_an_empty_folder()
    {
        var home = Path.Combine(_folder, "home");

        var placed = ResultsPackageFile.PlaceResults(Package(2), home);

        Assert.Equal(Path.Combine(home, GameResultsStore.FileName(Results(2))), placed);
        Assert.Equal(Results(2).Events.Count, GameResultsStore.Load(placed).Events.Count);
        Assert.Equal("log line", File.ReadAllText(Path.Combine(home, GameResultsStore.LogFileName(Results(2)))));
    }

    [Fact]
    public void PlaceResults_keeps_the_home_file_when_it_has_more_events()
    {
        var home = Path.Combine(_folder, "home");
        var homeResults = Results(5);
        homeResults.StartedAt = T.AddHours(-1); // started at home first, so another file name
        var homePath = GameResultsStore.Save(home, homeResults);

        var placed = ResultsPackageFile.PlaceResults(Package(2), home);

        Assert.Equal(homePath, placed);
        Assert.Equal(homeResults.Events.Count, GameResultsStore.Load(homePath).Events.Count);
        var away = Directory.GetFiles(home, "*.away.json").Single();
        Assert.Equal(Results(2).Events.Count, GameResultsStore.Load(away).Events.Count);
    }

    [Fact]
    public void PlaceResults_keeps_the_away_file_when_it_has_more_events()
    {
        var home = Path.Combine(_folder, "home");
        var homeResults = Results(1);
        homeResults.StartedAt = T.AddHours(-1);
        var homePath = GameResultsStore.Save(home, homeResults);

        var placed = ResultsPackageFile.PlaceResults(Package(4), home);

        Assert.Equal(Path.Combine(home, GameResultsStore.FileName(Results(4))), placed);
        Assert.False(File.Exists(homePath));
        var kept = Directory.GetFiles(home, "*.home.json").Single();
        Assert.Equal(homeResults.Events.Count, GameResultsStore.Load(kept).Events.Count);
        Assert.Equal(Results(4).Events.Count, GameResultsStore.FindSession(home, _sessionId)!.Events.Count);
    }

    [Fact]
    public void PlaceResults_twice_keeps_one_file()
    {
        var home = Path.Combine(_folder, "home");

        ResultsPackageFile.PlaceResults(Package(2), home);
        var placed = ResultsPackageFile.PlaceResults(Package(2), home);

        Assert.Equal([Path.GetFileName(placed)], Directory.GetFiles(home, "*.json").Select(Path.GetFileName));
    }

    [Fact]
    public void PlaceResults_of_a_later_snapshot_replaces_the_earlier_one_in_place()
    {
        var home = Path.Combine(_folder, "home");
        var early = Results(1);
        early.Events.RemoveAt(early.Events.Count - 1); // the correction comes later: the early file is a prefix
        ResultsPackageFile.PlaceResults(Package(1) with { Results = early }, home);

        var placed = ResultsPackageFile.PlaceResults(Package(1), home);

        Assert.Equal([Path.GetFileName(placed)], Directory.GetFiles(home, "*.json").Select(Path.GetFileName));
        Assert.Equal(Results(1).Events.Count, GameResultsStore.Load(placed!).Events.Count);
    }

    [Fact]
    public void PlaceResults_never_overwrites_a_kept_copy()
    {
        var home = Path.Combine(_folder, "home");
        var homeResults = Results(1);
        homeResults.StartedAt = T.AddHours(-1);
        var homePath = GameResultsStore.Save(home, homeResults);
        var earlierCopy = homePath[..^".json".Length] + ".home.json";
        File.WriteAllText(earlierCopy, File.ReadAllText(homePath).Replace("\"format\": 2", "\"format\": 1"));
        var before = File.ReadAllText(earlierCopy);

        ResultsPackageFile.PlaceResults(Package(4), home);

        Assert.Equal(before, File.ReadAllText(earlierCopy));
        Assert.Equal(2, Directory.GetFiles(home, "*.home*.json").Length);
    }

    [Fact]
    public void Log_file_name_is_the_results_name_with_log_txt()
    {
        var results = Results(1);

        Assert.Equal(GameResultsStore.FileName(results)[..^".json".Length] + ".log.txt", GameResultsStore.LogFileName(results));
    }
}
