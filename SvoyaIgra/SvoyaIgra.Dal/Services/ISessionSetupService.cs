using SvoyaIgra.Dal.Dto;

namespace SvoyaIgra.Dal.Services;

/// <summary>
/// Preparation of a game: sessions, people, host and teams, the board per cell, specials, the final,
/// the check before loading, the lock after the start and notes. All game rules live here.
/// </summary>
public interface ISessionSetupService
{
    /// <summary>All sessions, newest first.</summary>
    Task<IReadOnlyList<SessionSummaryDto>> GetSessionsAsync();

    Task<SessionSummaryDto?> GetSessionAsync(Guid sessionId);

    /// <summary>A prepared session with four teams named Red, Green, Blue, Yellow and no members.</summary>
    Task<Guid> CreateSessionAsync(string lang, string? name);

    /// <summary>All people, by name.</summary>
    Task<IReadOnlyList<PersonDto>> GetPeopleAsync();

    /// <summary>A new person; an author can be linked to one person only (<see cref="SetupRuleException"/>).</summary>
    Task<PersonDto> CreatePersonAsync(string name, int? authorId);

    /// <summary>The host; a team member cannot host (<see cref="SetupRuleException"/>).</summary>
    Task SetHostAsync(Guid sessionId, int? personId);

    /// <summary>Replaces a team's members. Refused after the start, for a person in another team or the host.</summary>
    Task SetTeamMembersAsync(Guid sessionId, int index, IReadOnlyList<int> personIds);

    /// <summary>A team's name is cosmetic: it can change at any time, also during the game.</summary>
    Task RenameTeamAsync(Guid sessionId, int index, string name);
}
