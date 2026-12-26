using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Dal.Dto;

public enum FreshFill
{
    /// <summary>The whole board anew, only with what the players have not heard.</summary>
    New,
    /// <summary>What is empty, only with what they have not heard.</summary>
    Empty,
    /// <summary>What is empty, with what they know least.</summary>
    EmptyWithHeard,
    /// <summary>What they have heard, what is not wanted and topics by a player: another question of the topic, or another topic. Without a fresh one it stays.</summary>
    Heard,
}

/// <param name="Rows">How many rows of the rounds the fresh topics can fill: some are only for one round.</param>
/// <param name="RoundAll">Topics that could be used if nobody had heard anything.</param>
/// <param name="Questions">Fresh ones of all wanted questions in round and final topics, also in topics that are not complete.</param>
/// <param name="People">What there would be without each of the players, those first who take most.</param>
public sealed record StockDto(int RoundFresh, int RoundAll, int Rows, int RowsNeeded, int FinalFresh, int FinalAll, int FinalNeeded, int Questions, int QuestionsAll,
    IReadOnlyList<StockWithoutDto> People);

public sealed record StockWithoutDto(int PersonId, string Name, int RoundFresh);

/// <summary>A game in which players of today heard a question.</summary>
public sealed record HeardDto(DateTime At, IReadOnlyList<string> People);

public sealed record HeardCellDto(CellKey Key, IReadOnlyList<HeardDto> Heard, bool IsUnwanted);

/// <param name="Heard">Of the questions it would come with.</param>
/// <param name="IsUnwanted">For some price it has only questions of an author who is not wanted.</param>
public sealed record FreshTopicDto(int TopicId, string Name, TopicRounds Rounds, bool FitsRound, IReadOnlyList<HeardDto> Heard, bool IsUnwanted);

public sealed record FreshQuestionDto(QuestionDto Question, string AuthorName, IReadOnlyList<HeardDto> Heard, bool IsUnwanted);
