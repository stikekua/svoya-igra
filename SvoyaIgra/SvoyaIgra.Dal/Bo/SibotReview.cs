namespace SvoyaIgra.Dal.Bo;

/// <summary>What was decided about a question of the Telegram bot. The bot keeps nothing of it.</summary>
public class SibotReview
{
    public Guid SibotQuestionId { get; set; }
    public Guid SibotTopicId { get; set; }
    /// <summary>Of the question as it was when this was decided: another one now means that its author changed it.</summary>
    public string ContentHash { get; set; } = null!;
    /// <summary><see cref="Dto.SubmissionStatus.Approved"/> or <see cref="Dto.SubmissionStatus.Rejected"/>.</summary>
    public int Status { get; set; }
    /// <summary>The question of the bank it became; null: rejected, or deleted from the bank since.</summary>
    public int? QuestionId { get; set; }
    public Question? Question { get; set; }
    public DateTime ReviewedAt { get; set; }
    public string? Note { get; set; }
}
