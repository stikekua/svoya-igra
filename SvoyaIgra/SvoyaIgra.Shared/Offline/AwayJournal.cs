using System.Text.Json;
using SvoyaIgra.Shared.GameResults;

namespace SvoyaIgra.Shared.Offline;

/// <summary>
/// What an away game (played from a package, without the database) wrote that the database would have kept:
/// start and finish, played cells, notes, text patches and team names. Times are UTC.
/// </summary>
public sealed record AwayJournal
{
    public const int CurrentFormat = 1;

    public int Format { get; set; } = CurrentFormat;
    public Guid SessionId { get; set; }
    public Guid PackageId { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public List<AwayPlayed> Played { get; set; } = [];
    public List<AwayNote> Notes { get; set; } = [];
    public List<AwayPatch> Patches { get; set; } = [];
    /// <summary>One per team index; the last rename wins.</summary>
    public List<AwayTeamName> TeamNames { get; set; } = [];
}

public sealed record AwayPlayed(int Round, int TopicOrder, int Level, DateTime At);

/// <summary>A note written away. Kind: 0 host, 1 auto (a text patch). Id: imported once.</summary>
public sealed record AwayNote(Guid Id, DateTime At, int Kind, string Text, int? Round, int? TopicOrder, int? Level, int? QuestionId);

/// <summary>A text patch of a cell written away; null = no patch of that part.</summary>
public sealed record AwayPatch(Guid Id, DateTime At, int Round, int TopicOrder, int Level, int? QuestionId, string? Text, string? Answer);

public sealed record AwayTeamName(int Index, string Name);

/// <summary>Reads and writes journal.json; a write goes through a temporary file, so a crash keeps the previous journal.</summary>
public static class AwayJournalStore
{
    public const string FileName = "journal.json";

    public static AwayJournal Load(string path)
    {
        var journal = JsonSerializer.Deserialize<AwayJournal>(File.ReadAllText(path), GameResultsStore.JsonOptions)
            ?? throw new InvalidDataException($"{path} is empty");
        if (journal.Format > AwayJournal.CurrentFormat)
            throw new InvalidDataException($"{path} has journal format {journal.Format}; this version reads up to {AwayJournal.CurrentFormat}");
        return journal;
    }

    public static void Save(string path, AwayJournal journal)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(journal, GameResultsStore.JsonOptions));
        File.Move(temp, path, overwrite: true);
    }
}
