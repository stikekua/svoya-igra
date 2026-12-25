namespace SvoyaIgra.Shared.Offline;

/// <summary>
/// One board cell of a game package: round 1-3 with level 1-5, or the final as round 4 with level 6.
/// Bank text and answer are the question as it is in the bank; the overrides are the host's text patches.
/// Special: 0 regular, 1 Cat in a bag, 2 Auction, 3 Daily Double. QuestionType: the bank's question type value.
/// </summary>
public sealed record PackageCell(
    int Round, int TopicOrder, int Level, int TopicId, string TopicName, string? SourceTopicName, int? QuestionId,
    string? BankText, string? BankAnswer, string? TextOverride, string? AnswerOverride, int QuestionType, string MultimediaId,
    int Special, int? CatPrice, bool IsChosen, DateTime? PlayedAt);

public sealed record PackageTeam(int Index, string Name, IReadOnlyList<string> Members);

/// <summary>What the game needs from the prepared session: host, teams and the board with the final.</summary>
public sealed record PackageGame(string? HostName, IReadOnlyList<PackageTeam> Teams, IReadOnlyList<PackageCell> Cells);

/// <summary>A file in the package: path with '/', size in bytes, SHA-256 in lower-case hex.</summary>
public sealed record PackageFileEntry(string Path, long Size, string Sha256);

/// <summary>
/// The package's first file. PackageId is new on every export; BoardHash is <see cref="BoardHash.Compute"/> of the cells.
/// Files lists every other file of the package (not the manifest itself).
/// </summary>
public sealed record PackageManifest(
    int Format, Guid PackageId, Guid SessionId, string? Name, string Lang, DateTime BuiltAt, string GameVersion, string BoardHash,
    IReadOnlyList<PackageFileEntry> Files)
{
    public const int CurrentFormat = 1;
}

/// <summary>A media file to put into a package. For is "Question" or "Answer".</summary>
public sealed record PackageMediaFile(string MultimediaId, string For, string FileName, string SourcePath);
