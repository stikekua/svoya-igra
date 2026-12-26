using System.ComponentModel;
using ModelContextProtocol;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Agents;

/// <param name="Id">Negative: a new topic that comes into the bank with the first question the user saves.</param>
/// <param name="Kind">"Round" or "Final".</param>
/// <param name="Rounds">The rounds the topic is for; empty: any.</param>
/// <param name="MissingLevels">Levels without a question; the topic cannot fill its row of the board.</param>
public sealed record AgentTopic(int Id, string Name, string Lang, string Kind, IReadOnlyList<int> Rounds, int Questions, IReadOnlyList<int> MissingLevels);

/// <param name="Text">In the question, its answer or the name of its topic; the case does not count.</param>
public sealed record AgentSearch(string? Text = null, int? TopicId = null, bool OnlyWithoutMedia = false, bool OnlyNeverPlayed = false, int Offset = 0);

/// <param name="Version">Changes with the type, level, text or answer; a change of the question has to name it.</param>
/// <param name="LacksMedia">Null: not known yet.</param>
/// <param name="HasDraft">Somebody is changing it: what is here is the stored text.</param>
public sealed record AgentQuestionRow(int Id, int TopicId, string Topic, QuestionType Type, int Level, string Text, string Answer, string Version,
    bool? LacksMedia, int TimesPlayed, bool HasDraft);

/// <param name="Total">All that were found; <paramref name="Questions"/> are a part of them, from <paramref name="Offset"/>.</param>
public sealed record AgentPage(int Total, int Offset, IReadOnlyList<AgentQuestionRow> Questions);

/// <summary>A question as an agent writes it.</summary>
public sealed record AgentQuestion(int TopicId, QuestionType Type, int Level, string Text, string Answer);

/// <summary>A question of the bank that is, or may be, the same.</summary>
/// <param name="Why">"same question", "same answer" or "similar text".</param>
public sealed record AgentTwin(int Id, string Topic, int Level, string Text, string Answer, string Why);

/// <param name="Problems">What keeps it from being stored; empty: nothing.</param>
/// <param name="Alike">Whoever heard one of them knows the answer. A hint, not a problem.</param>
public sealed record AgentCheck(IReadOnlyList<string> Problems, IReadOnlyList<AgentTwin> Alike);

public sealed record AgentSetProblem(int? Line, bool IsError, string? Topic, string Message);

/// <param name="Existing">Questions the bank has already; an import skips them.</param>
public sealed record AgentSetCheck(bool CanImport, int New, int Updated, int Existing, IReadOnlyList<AgentSetProblem> Problems);

/// <summary>What a draft makes of a question; null: that part stays as it is.</summary>
public sealed record AgentChange(QuestionType? Type = null, int? Level = null, string? Text = null, string? Answer = null);

/// <summary>A topic the bank does not have.</summary>
/// <param name="Rounds">The rounds it is for, for example [2, 3]; none: any.</param>
public sealed record AgentNewTopic(
    [property: Description("At most 50 characters")] string Name,
    [property: Description("The language of its questions, for example \"ru\"")] string Lang,
    [property: Description("A topic of the final: one question of level 6")] bool IsFinal = false,
    [property: Description("The rounds it is for: [1], [2], [3], [1,2] or [2,3]; leave out for any")] IReadOnlyList<int>? Rounds = null);

/// <summary>A file on the PC of the user.</summary>
public sealed record AgentFile(
    [property: Description("Question: shown or played with the question. Answer: with the right answer")] MultimediaForEnum Place,
    [property: Description("The full path of the file on this PC")] string Path);

/// <param name="Id">Negative: a new question. Positive: the question of the bank it changes.</param>
/// <param name="TopicId">Negative: a new topic; use it for its next questions.</param>
/// <param name="Files">Those that come with the draft, "Answer/answer.jpg"; none for a question of the bank: it keeps its own.</param>
public sealed record AgentDraft(int Id, int TopicId, string Topic, QuestionType Type, int Level, string Text, string Answer, IReadOnlyList<string> Files);

/// <summary>
/// The question bank as an agent sees it. No names of people, no notes of hosts, no paths and no addresses: what is returned
/// here leaves this PC with the model the agent uses.
/// </summary>
public interface IAgentBank
{
    Task<IReadOnlyList<AgentTopic>> GetTopicsAsync(string? lang, bool onlyIncomplete);
    Task<AgentPage> FindAsync(AgentSearch search);

    /// <param name="questionId">The question it is a new text of; null: a new one.</param>
    Task<AgentCheck> CheckAsync(AgentQuestion question, int? questionId);

    /// <summary>What an import of this CSV would do; nothing is written.</summary>
    Task<AgentSetCheck> CheckSetAsync(string csv, string lang);

    /// <summary>A new question waits for the user, who stores it or throws it away.</summary>
    /// <param name="newTopic">Where it goes instead of <see cref="AgentQuestion.TopicId"/>; one of that name the bank has is taken.</param>
    Task<AgentDraft> DraftNewAsync(AgentQuestion question, AgentNewTopic? newTopic, IReadOnlyList<AgentFile> files);

    /// <param name="id">A question of the bank, or a draft for a new one.</param>
    /// <param name="version">Of the question of the bank as the agent read it; a draft needs none.</param>
    /// <param name="files">They replace those of the place they are for.</param>
    Task<AgentDraft> DraftChangeAsync(int id, string? version, AgentChange change, IReadOnlyList<AgentFile> files);

    /// <summary>The drafts of agents that still wait.</summary>
    Task<IReadOnlyList<AgentDraft>> GetDraftsAsync();
}

/// <summary>The bank says no; the agent gets the message. The text of any other exception stays here.</summary>
public sealed class AgentRefusedException(string message) : McpException(message);
