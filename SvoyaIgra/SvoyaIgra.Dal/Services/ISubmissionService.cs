using SvoyaIgra.Dal.Dto;

namespace SvoyaIgra.Dal.Services;

/// <summary>
/// The questions people sent to the Telegram bot and the decisions about them. Both live in the database of the bot; this program
/// writes only the decisions there. Refusals are <see cref="BankRuleException"/>.
/// </summary>
public interface ISubmissionService
{
    /// <summary>False: this PC does not know where the bot is.</summary>
    bool IsConfigured { get; }

    Task<IReadOnlyList<BotTopic>> ReadAsync();

    /// <summary>Refused if the question or its topic is not any more as it was read.</summary>
    /// <param name="status"><see cref="SubmissionStatus.New"/>: an earlier decision is taken back.</param>
    /// <param name="note">What the author reads.</param>
    /// <param name="together">Done before the decision is final; if it fails, there is none.</param>
    Task DecideAsync(BotTopic topic, BotQuestion question, SubmissionStatus status, string? note = null, Func<Task>? together = null);
}
