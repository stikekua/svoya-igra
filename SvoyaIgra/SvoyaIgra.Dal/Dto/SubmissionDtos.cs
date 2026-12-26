using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Dal.Dto;

/// <summary>Who has a topic of the Telegram bot. The bot keeps it and tells the author; a draft is not shown here.</summary>
public enum TopicState
{
    /// <summary>It waits for the reviewer. Its author may still take it back.</summary>
    Submitted,
    /// <summary>The reviewer has it: its author cannot change anything.</summary>
    InReview,
    /// <summary>Its author has to correct something.</summary>
    Returned,
    /// <summary>It is in the bank.</summary>
    Accepted,
}

/// <summary>What the reviewer says about one question.</summary>
public enum QuestionMark
{
    None,
    Good,
    Fix,
    /// <summary>Its author has changed it after <see cref="Fix"/>. Only the bot says so.</summary>
    Fixed,
    /// <summary>It does not go to the bank with its topic.</summary>
    Rejected,
}

/// <summary>A file in the media store of the bot.</summary>
public sealed record BotFile(string MultimediaId, MultimediaForEnum For, string Name);

/// <summary>The question as the reviewer corrected it. The bot keeps it until the topic is accepted or its author changes the question.</summary>
public sealed record Correction(QuestionType Type, QuestionDifficulty Level, string Text, string Answer);

/// <param name="Text">A picture or a video may have none.</param>
/// <param name="Note">For its author: what to correct, or why not.</param>
public sealed record BotQuestion(Guid Id, QuestionType Type, int Level, string? Text, string Answer, BotFile? File, BotFile? AnswerFile,
    QuestionMark Mark = QuestionMark.None, string? Note = null, Correction? Correction = null);

/// <param name="Round">The round of the game its author meant it for.</param>
/// <param name="StateAt">As the bot has it. With the state it says whether the topic is still where it was when it was read.</param>
/// <param name="StateNote">What its author was told about the topic the last time.</param>
public sealed record BotTopic(Guid Id, string Name, string Lang, int Round, long AuthorTelegramId, string AuthorName, TopicState State, DateTime StateAt, string? StateNote,
    IReadOnlyList<BotQuestion> Questions)
{
    public TopicRounds Rounds => Round is >= 1 and <= 3 ? (TopicRounds)Round : TopicRounds.Any;
}
