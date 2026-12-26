using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Dal.Dto;

/// <summary>What was decided about a question of the Telegram bot. The bot keeps it and tells the author.</summary>
public enum SubmissionStatus
{
    /// <summary>Nobody has looked at it yet.</summary>
    New,
    /// <summary>Its author has changed it after it was returned: it waits again.</summary>
    Fixed,
    /// <summary>Its author has to change something.</summary>
    Returned,
    /// <summary>It is in the bank; the author cannot change it any more.</summary>
    Approved,
    Rejected,
}

/// <summary>A file in the media store of the bot.</summary>
/// <param name="Version">Another one when its author replaced the file: that keeps the name.</param>
public sealed record BotFile(string MultimediaId, MultimediaForEnum For, string Name, string? Version);

/// <param name="Text">A picture or a video may have none.</param>
/// <param name="Note">What was written to the author with the last decision.</param>
/// <param name="ReviewedAt">UTC.</param>
public sealed record BotQuestion(Guid Id, QuestionType Type, int Level, string? Text, string Answer, BotFile? File, BotFile? AnswerFile,
    SubmissionStatus Status = SubmissionStatus.New, string? Note = null, DateTime? ReviewedAt = null)
{
    public bool IsWaiting => Status is SubmissionStatus.New or SubmissionStatus.Fixed;
}

/// <param name="Round">The round of the game its author meant it for.</param>
public sealed record BotTopic(Guid Id, string Name, string Lang, int Round, long AuthorTelegramId, string AuthorName, IReadOnlyList<BotQuestion> Questions)
{
    public TopicRounds Rounds => Round is >= 1 and <= 3 ? (TopicRounds)Round : TopicRounds.Any;
}
