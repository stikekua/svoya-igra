using SvoyaIgra.Shared.Entities;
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

    /// <summary>
    /// The number of players (teams), 2..4: fewer drops the last teams with their people and the final topics above
    /// teams + 1; more adds teams with the default names. Refused after the start.
    /// </summary>
    Task SetTeamCountAsync(Guid sessionId, int count);

    /// <summary>Every cell, ordered by round, topic order and level.</summary>
    Task<IReadOnlyList<BoardCellDto>> GetBoardAsync(Guid sessionId);

    /// <summary>
    /// Fills the board at random: 18 round topics with every level, teams + 1 final topics, one question per cell,
    /// skipping topics of playing authors. <paramref name="onlyEmpty"/> keeps what is there and fills the gaps.
    /// </summary>
    Task FillRandomAsync(Guid sessionId, bool onlyEmpty);

    /// <summary>Questions of the cell's topic and level (the current one included).</summary>
    Task<OptionsDto<QuestionOptionDto>> GetQuestionOptionsAsync(Guid sessionId, CellKey cell);

    /// <summary>Puts another question of the same topic and level into the cell; clears a text patch.</summary>
    Task ReplaceQuestionAsync(Guid sessionId, CellKey cell, int questionId);

    /// <summary>Topics that can replace a topic of the board: valid, not on the board, not a Cat's topic, not excluded.</summary>
    Task<OptionsDto<TopicOptionDto>> GetTopicOptionsAsync(Guid sessionId, int round, int topicOrder);

    /// <summary>Puts another topic into a board row, with a random question per level; its specials go.</summary>
    Task ReplaceTopicAsync(Guid sessionId, int round, int topicOrder, int topicId);

    /// <summary>Number of questions per level in the bank.</summary>
    Task<IReadOnlyDictionary<int, int>> GetTopicLevelCountsAsync(int topicId);

    /// <summary>Swaps two round topics (rounds 1-3) with their cells; a Cat's price resets to its new nominal.</summary>
    Task MoveTopicAsync(Guid sessionId, int round, int topicOrder, int toRound, int toTopicOrder);

    /// <summary>
    /// Makes a round cell regular, a Cat in a bag or an Auction. At most one of each per topic and two per round.
    /// A Cat needs a question of a round topic that is not on the board and a price; going back from a Cat
    /// puts a random question of the cell's own topic and level into it again.
    /// </summary>
    Task SetSpecialAsync(Guid sessionId, CellKey cell, SpecialKind special, int? catQuestionId = null, int? catPrice = null);

    /// <summary>Round topics a Cat can take its question from: off the board, not excluded.</summary>
    Task<OptionsDto<TopicOptionDto>> GetCatTopicOptionsAsync(Guid sessionId);

    /// <summary>A random question for a Cat, or null when no topic is free.</summary>
    Task<QuestionDto?> RandomCatQuestionAsync(Guid sessionId);

    /// <summary>The game left PreGame: the board is locked from now on. Only the first call counts.</summary>
    Task MarkStartedAsync(Guid sessionId);

    /// <summary>The game reached Results. Only the first call counts.</summary>
    Task MarkFinishedAsync(Guid sessionId);

    /// <summary>The cell's question was opened in the game. Only the first call counts.</summary>
    Task MarkPlayedAsync(Guid sessionId, CellKey cell);

    /// <summary>Patches the text or answer of a cell (a typo…); blank = no patch. The bank keeps its text. Leaves a note.</summary>
    Task SetOverrideAsync(Guid sessionId, CellKey cell, string? text, string? answer);

    /// <summary>A host note, about the game or about a cell and its question.</summary>
    Task<SessionNoteDto> AddNoteAsync(Guid sessionId, string text, CellKey? cell = null, int? questionId = null);

    /// <summary>The notes of a game, in order.</summary>
    Task<IReadOnlyList<SessionNoteDto>> GetNotesAsync(Guid sessionId);

    /// <summary>Notes about a question from every game, newest first.</summary>
    Task<IReadOnlyList<QuestionNoteDto>> GetQuestionNotesAsync(int questionId);

    /// <summary>What keeps the board from being played (errors) and what the host may want to look at (warnings).</summary>
    Task<IReadOnlyList<SetupProblemDto>> CheckAsync(Guid sessionId);
}
