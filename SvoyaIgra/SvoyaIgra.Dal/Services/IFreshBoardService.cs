using SvoyaIgra.Dal.Dto;

namespace SvoyaIgra.Dal.Services;

/// <summary>
/// Puts the board of a session together from what its players have not heard (<see cref="Shared.Rules.Stock"/>). The other rules
/// and changes of a board are those of <see cref="ISessionSetupService"/>, and what it refuses is refused here too.
/// </summary>
public interface IFreshBoardService
{
    /// <summary>What is left for the players of the session, whatever is on its board.</summary>
    /// <param name="unwantedAuthors">Whose questions are not to be used; so in every method here.</param>
    Task<StockDto> GetStockAsync(Guid sessionId, IReadOnlyCollection<int> unwantedAuthors);

    /// <summary>The same for a language and nobody in particular: what no game has opened.</summary>
    Task<StockDto> GetStockAsync(string lang, IReadOnlyCollection<int> unwantedAuthors);

    Task FillAsync(Guid sessionId, FreshFill fill, IReadOnlyCollection<int> unwantedAuthors);

    /// <summary>The cells whose question the players have heard, or that is not wanted.</summary>
    Task<IReadOnlyList<HeardCellDto>> GetHeardAsync(Guid sessionId, IReadOnlyCollection<int> unwantedAuthors);

    /// <summary>Topics for a row: those for its round first, of them the least known.</summary>
    Task<IReadOnlyList<FreshTopicDto>> GetTopicOptionsAsync(Guid sessionId, int round, int topicOrder, IReadOnlyCollection<int> unwantedAuthors);

    /// <summary>Puts a topic into a row, also an empty one, with the questions the players know least.</summary>
    Task ReplaceTopicAsync(Guid sessionId, int round, int topicOrder, int topicId, IReadOnlyCollection<int> unwantedAuthors);

    /// <summary>Questions for a cell, the least known first.</summary>
    Task<IReadOnlyList<FreshQuestionDto>> GetQuestionOptionsAsync(Guid sessionId, CellKey cell, IReadOnlyCollection<int> unwantedAuthors);

    /// <summary>A fresh question for a Cat from a topic that is not on the board; null: there is none.</summary>
    Task<QuestionDto?> GetCatQuestionAsync(Guid sessionId, IReadOnlyCollection<int> unwantedAuthors);
}
