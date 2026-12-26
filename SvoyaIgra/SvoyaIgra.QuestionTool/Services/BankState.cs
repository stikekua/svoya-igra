using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.Services;

/// <summary>The bank as it was read last; one for all screens.</summary>
public sealed class BankState(IQuestionBankService bank)
{
    public IReadOnlyList<BankTopicDto> Topics { get; private set; } = [];

    public IEnumerable<BankQuestionDto> Questions => Topics.SelectMany(t => t.Questions);

    public async Task LoadAsync() => Topics = await bank.GetBankAsync();
}

public static class BankCounts
{
    /// <summary>How many of the levels 1–5 have a question.</summary>
    public static int LevelsWithQuestions(BankTopicDto topic) =>
        topic.Questions.Select(q => (int)q.Difficulty).Where(l => l is >= 1 and <= BoardRules.LevelsCount).Distinct().Count();

    /// <summary>A round topic that cannot fill its row of the board.</summary>
    public static bool IsIncomplete(BankTopicDto topic) =>
        topic.Difficulty == TopicDifficulty.Round && LevelsWithQuestions(topic) < BoardRules.LevelsCount;

    public static string KindName(TopicDifficulty kind) => kind == TopicDifficulty.Final ? "финал" : "раунд";
}
