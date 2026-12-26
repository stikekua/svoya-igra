using SvoyaIgra.Dal.Dto;

namespace SvoyaIgra.Dal.Services;

/// <summary>The question bank as a whole: what the Question tool shows and what an import writes.</summary>
public interface IQuestionBankService
{
    /// <summary>All topics by name, their questions by level.</summary>
    Task<IReadOnlyList<BankTopicDto>> GetBankAsync();

    /// <summary>
    /// All or nothing. A question the topic has already (<see cref="Shared.Rules.QuestionKey"/>) is skipped; if it has no media
    /// and the imported one has an Id, it gets that Id.
    /// </summary>
    Task<BankImportResult> ImportAsync(BankImport import);

    /// <summary>All games with a board, their questions, and the notes of the hosts about them.</summary>
    Task<BankGamesDto> GetGamesAsync();

    /// <summary>The text patch of a question in this game is not wanted in the bank.</summary>
    Task DismissPatchAsync(Guid gameId, int questionId);

    /// <summary>The Ids of media of all questions, in lower case.</summary>
    Task<IReadOnlySet<string>> GetUsedMultimediaIdsAsync();

    /// <summary>Whether another question has the same media: changing the files of one would change the other.</summary>
    Task<bool> IsMultimediaSharedAsync(int questionId);
}
