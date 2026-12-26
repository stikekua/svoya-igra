using SvoyaIgra.Dal.Dto;

namespace SvoyaIgra.Dal.Services;

/// <summary>
/// The topics people sent to the Telegram bot. Their states and the marks of the questions live in the database of the bot; this
/// program writes only those there. Refusals are <see cref="BankRuleException"/>.
/// </summary>
public interface ISubmissionService
{
    /// <summary>False: this PC does not know where the bot is.</summary>
    bool IsConfigured { get; }

    /// <summary>Without the drafts.</summary>
    Task<IReadOnlyList<BotTopic>> ReadAsync();

    /// <summary>Refused if the topic is not any more where it was when it was read, or its marks are not those of <paramref name="topic"/>.</summary>
    /// <param name="note">For its author; only for a topic that is returned or accepted.</param>
    /// <param name="together">Done before the move is final; if it fails, the topic stays.</param>
    Task MoveAsync(BotTopic topic, TopicState to, string? note = null, Func<Task>? together = null);

    /// <summary>Only while the topic is in review. Its author sees it when the topic is given back.</summary>
    Task MarkAsync(BotTopic topic, Guid questionId, QuestionMark mark, string? note = null, Correction? correction = null);
}
