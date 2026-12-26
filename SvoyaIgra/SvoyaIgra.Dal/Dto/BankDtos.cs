using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Dal.Dto;

/// <param name="MultimediaId">As it is stored (old Ids are in upper case); null: no media.</param>
public sealed record BankQuestionDto(int Id, int TopicId, QuestionType Type, QuestionDifficulty Difficulty, string Text, string Answer,
    int AuthorId, string AuthorName, string? MultimediaId);

public sealed record BankTopicDto(int Id, string Name, string Lang, TopicDifficulty Difficulty, IReadOnlyList<BankQuestionDto> Questions,
    TopicRounds Rounds = TopicRounds.Any);

/// <summary>Questions of one author in one language.</summary>
public sealed record BankImport(string AuthorName, string Lang, IReadOnlyList<BankImportTopic> Topics);

/// <param name="Rounds">Only for a new topic; one of the bank keeps its own.</param>
/// <param name="TopicId">The topic of the bank the questions go to; null: the one of this name, language and kind, or a new one.</param>
public sealed record BankImportTopic(int? TopicId, string Name, TopicDifficulty Difficulty, IReadOnlyList<BankImportQuestion> Questions,
    TopicRounds Rounds = TopicRounds.Any);

/// <param name="UpdateId">The question of the bank that gets this type, level, text and answer; null: a new one.</param>
public sealed record BankImportQuestion(QuestionType Type, QuestionDifficulty Difficulty, string Text, string Answer, string? MultimediaId,
    int? UpdateId = null);

/// <param name="MediaAdded">Questions that were there without media and got them.</param>
public sealed record BankImportResult(int Added, int Skipped, int MediaAdded, int TopicsCreated, int Updated = 0);
