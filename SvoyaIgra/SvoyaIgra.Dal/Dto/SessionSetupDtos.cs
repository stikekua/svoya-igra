namespace SvoyaIgra.Dal.Dto;

/// <summary>Prepared: not started. Playing: left PreGame, no Results yet. Played: reached Results.</summary>
public enum SessionStatus { Prepared, Playing, Played }

public sealed record PersonDto(int Id, string Name, int? AuthorId, string? AuthorName);

public sealed record TeamDto(int Index, string Name, IReadOnlyList<PersonDto> Members);

public sealed record SessionSummaryDto(
    Guid Id, DateTime CreatedAt, string? Name, string Lang, SessionStatus Status, PersonDto? Host, IReadOnlyList<TeamDto> Teams);

/// <summary>A change refused by a game rule (Cat and Auction limits, one person per team…); the message is shown to the host.</summary>
public class SetupRuleException(string message) : InvalidOperationException(message);

/// <summary>A change refused because the game has started (or the cell was played).</summary>
public class SetupLockedException(string message) : InvalidOperationException(message);
