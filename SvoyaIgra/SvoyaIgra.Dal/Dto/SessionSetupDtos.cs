using SvoyaIgra.Shared.Rules;
using SvoyaIgra.Shared.Entities;
namespace SvoyaIgra.Dal.Dto;

/// <summary>Prepared: not started. Playing: left PreGame, no Results yet. Played: reached Results.</summary>
public enum SessionStatus { Prepared, Playing, Played }

/// <summary>A board cell: round 1-3 with level 1-5, or the final as round 4 with level 6.</summary>
public sealed record CellKey(int Round, int TopicOrder, int Level)
{
    public bool IsFinal => Round == BoardRules.FinalRound;
}

/// <summary>An earlier started game that had the same question or topic, and who played in it.</summary>
public sealed record PlayedBeforeDto(Guid SessionId, DateTime StartedAt, IReadOnlyList<string> People);

/// <summary>
/// One cell as the setup shows it. Question is null for an empty cell or a deleted question.
/// For a Cat, Question is from another topic, named in SourceTopicName.
/// AuthorPlays: the cell's topic or the Cat's topic has a question by a person who plays today.
/// </summary>
public sealed record BoardCellDto(
    CellKey Key, int TopicId, string TopicName, QuestionDto? Question, string? AuthorName, string? SourceTopicName,
    SpecialKind Special, int? CatPrice, string? TextOverride, string? AnswerOverride, bool IsChosen, DateTime? PlayedAt,
    bool AuthorPlays, IReadOnlyList<PlayedBeforeDto> PlayedBefore);

public sealed record QuestionOptionDto(QuestionDto Question, string AuthorName, IReadOnlyList<PlayedBeforeDto> PlayedBefore);

public sealed record TopicOptionDto(int TopicId, string Name, IReadOnlyList<PlayedBeforeDto> PlayedBefore, TopicRounds Rounds);

/// <summary>What can be chosen, and how many were left out because their author plays today.</summary>
public sealed record OptionsDto<T>(IReadOnlyList<T> Options, int HiddenCount);

/// <summary>Host: written by the host in the cockpit. Auto: written by the setup for a replace or a text patch.</summary>
public enum NoteKind
{
    Host = 0, Auto = 1,
    /// <summary>The Question tool: the text patch of this question is not wanted in the bank.</summary>
    Bank = 2,
}

/// <summary>A note of a game, about the game or about one cell and its question.</summary>
public sealed record SessionNoteDto(int Seq, DateTime At, NoteKind Kind, string Text, CellKey? Cell, int? QuestionId);

/// <summary>A note about a question, from any game.</summary>
public sealed record QuestionNoteDto(Guid SessionId, DateTime At, NoteKind Kind, string Text);

/// <summary>What <see cref="SetupProblemDto"/> is about, for a program that says it in its own words.</summary>
public enum SetupProblemKind
{
    AuthorPlays, OtherRounds, EmptyCell, DeletedQuestion, BadOptions, CatWithoutPrice, CatAuthorPlays, PlayedBefore, MissingTopic, TooManySpecials, NoFinal, FinalCount,
    NoHost, TeamWithoutName, TeamWithoutPlayers,
}

/// <summary>Something the check found. Errors keep the board from being loaded into the game; warnings do not.</summary>
/// <param name="Text">In English, for the Game.</param>
/// <param name="Team">The index of the team it is about.</param>
public sealed record SetupProblemDto(CellKey? Cell, bool IsError, string Text, SetupProblemKind Kind, int? Team = null);

public sealed record PersonDto(int Id, string Name, int? AuthorId, string? AuthorName);

public sealed record TeamDto(int Index, string Name, IReadOnlyList<PersonDto> Members);

/// <summary>AwayPackageId: a package was exported for an away game; the session is frozen at home while it is set.</summary>
public sealed record SessionSummaryDto(
    Guid Id, DateTime CreatedAt, string? Name, string Lang, SessionStatus Status, PersonDto? Host, IReadOnlyList<TeamDto> Teams,
    Guid? AwayPackageId = null);

/// <summary>What was refused, for a program that says it in its own words.</summary>
public enum SetupRefusal { Other, SpecialLimit, HostPlays, PlaysTwice, AuthorTaken, TopicNotFree, AuthorPlays, QuestionGone }

/// <summary>A change refused by a game rule (Cat and Auction limits, one person per team…); the message is shown to the host.</summary>
public class SetupRuleException(string message, SetupRefusal refusal = SetupRefusal.Other) : InvalidOperationException(message)
{
    public SetupRefusal Refusal { get; } = refusal;
}

/// <summary>A change refused because the game has started (or the cell was played).</summary>
public class SetupLockedException(string message) : InvalidOperationException(message);
