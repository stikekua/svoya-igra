using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Dal.Dto;

/// <summary>The sessions GameSmoke plays by itself in the database it is pointed at: nobody heard a question there.</summary>
internal static class AutomaticGames
{
    private const string Name = "Smoke";

    public static bool Has(string? sessionName) => sessionName == Name || sessionName?.StartsWith(Name + " ", StringComparison.Ordinal) == true;
}

/// <summary>What the games know about the questions of the bank.</summary>
public sealed record BankGamesDto(IReadOnlyList<BankGameDto> Games, IReadOnlyList<QuestionUseDto> Uses, IReadOnlyList<QuestionRemarkDto> Notes)
{
    public static BankGamesDto Empty { get; } = new([], [], []);
}

/// <param name="Name">Its name, or its date if it has none.</param>
/// <param name="IsFinished">Its results were shown; until then its board can still be played.</param>
/// <param name="People">The host and who played.</param>
/// <param name="TopicIds">The topics on its board.</param>
/// <param name="PlayerAuthorIds">Players who write questions: a topic with one of theirs cannot be on the board.</param>
/// <param name="IsAway">Its package was exported: what changes here does not reach it any more.</param>
public sealed record BankGameDto(Guid Id, string Name, DateTime Date, bool IsFinished, IReadOnlyList<GamePersonDto> People,
    bool IsStarted = false, bool IsAway = false, IReadOnlyList<int>? TopicIds = null, IReadOnlyList<int>? PlayerAuthorIds = null);

public sealed record GamePersonDto(int Id, string Name);

/// <summary>A question on the board of a game.</summary>
/// <param name="PlayedAt">When it was opened; null: nobody heard it there.</param>
/// <param name="TextPatch">The text it had in this game only; null: that of the bank.</param>
public sealed record QuestionUseDto(Guid GameId, int QuestionId, DateTime? PlayedAt, string? TextPatch, string? AnswerPatch,
    bool IsPatchDismissed = false);

/// <summary>A note the host wrote about a question.</summary>
public sealed record QuestionRemarkDto(Guid GameId, int QuestionId, DateTime At, string Text);

/// <summary>A change of the bank that is refused; the message is for the user, in Russian.</summary>
public sealed class BankRuleException(string message) : InvalidOperationException(message);
