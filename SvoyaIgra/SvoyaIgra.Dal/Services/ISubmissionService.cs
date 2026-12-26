using SvoyaIgra.Dal.Dto;

namespace SvoyaIgra.Dal.Services;

/// <summary>The questions people sent to the Telegram bot; only read, the bot is another program.</summary>
public interface IBotSource
{
    Task<IReadOnlyList<BotTopic>> ReadAsync();
}

/// <summary>What the bot has and what was decided about it. Refusals are <see cref="BankRuleException"/>.</summary>
public interface ISubmissionService
{
    /// <summary>False: this PC does not know where the bot is.</summary>
    bool IsConfigured { get; }

    Task<IReadOnlyList<SubmittedTopic>> GetAsync();

    /// <summary>
    /// Everything or nothing. A question that is in the bank from before gets the texts, the type and new files, and stays where it is;
    /// one the topic has already is only linked. Returns the Id of the question in the bank.
    /// </summary>
    Task<int> ApproveAsync(Approval approval);

    Task RejectAsync(BotTopic topic, BotQuestion question, string? note, DateTime? filesAt = null);

    /// <summary>It waits again.</summary>
    Task ReopenAsync(Guid questionId);
}
