using System.Security.Cryptography;
using System.Text;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Dal.Dto;

/// <summary>A file in the media store of the bot.</summary>
public sealed record BotFile(string MultimediaId, MultimediaForEnum For, string Name);

/// <param name="Text">A picture or a video may have none.</param>
public sealed record BotQuestion(Guid Id, QuestionType Type, int Level, string? Text, string Answer, BotFile? File, BotFile? AnswerFile)
{
    /// <summary>Of everything its author can change, except what is inside the files: a replaced file has the same key.</summary>
    public string Hash => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
        string.Join('\u001f', (int)Type, Level, Text ?? "\0", Answer, Key(File), Key(AnswerFile)))));

    private static string Key(BotFile? file) => file == null ? "" : $"{file.MultimediaId}/{file.For}/{file.Name}";
}

/// <param name="Round">The round of the game its author meant it for.</param>
public sealed record BotTopic(Guid Id, string Name, string Lang, int Round, long AuthorTelegramId, string AuthorName, IReadOnlyList<BotQuestion> Questions)
{
    public TopicRounds Rounds => Round is >= 1 and <= 3 ? (TopicRounds)Round : TopicRounds.Any;
}

public enum SubmissionStatus { New = 0, Approved = 1, Rejected = 2, Changed = 3 }

/// <param name="BankQuestionId">The question of the bank it became, if that is still there.</param>
/// <param name="ReviewedAt">UTC.</param>
/// <param name="FilesSeenAt">The date of the newest file at the last decision, UTC.</param>
/// <param name="FilesTakenAt">The date of the files the bank has, UTC.</param>
public sealed record SubmittedQuestion(BotQuestion Question, SubmissionStatus Status, int? BankQuestionId, DateTime? ReviewedAt, string? Note,
    DateTime? FilesSeenAt = null, DateTime? FilesTakenAt = null);

/// <param name="BankTopicId">The topic of the bank its approved questions are in.</param>
/// <param name="BankAuthorId">The author of the bank with this Telegram Id.</param>
public sealed record SubmittedTopic(BotTopic Topic, int? BankTopicId, int? BankAuthorId, IReadOnlyList<SubmittedQuestion> Questions);

/// <summary>A question as the user corrected it.</summary>
/// <param name="TopicId">Null: the topic with <paramref name="TopicName"/>, a new one if there is none.</param>
/// <param name="AuthorId">Null: the author with <paramref name="AuthorName"/>, a new one if there is none.</param>
/// <param name="FilesAt">The date of the newest file of the bot the user saw; null: none, or not known.</param>
/// <param name="MultimediaId">Its files in the store of the game; null: none, and a question that is in the bank already keeps its own.</param>
public sealed record Approval(BotTopic Topic, BotQuestion Question, int? TopicId, string TopicName, int? AuthorId, string AuthorName,
    QuestionType Type, QuestionDifficulty Level, string Text, string Answer, string? MultimediaId, DateTime? FilesAt = null);
