using System.ComponentModel;
using ModelContextProtocol.Server;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Agents;

/// <summary>The commands of the agents. They decide nothing: every rule is behind <see cref="IAgentBank"/>.</summary>
[McpServerToolType]
public sealed class BankTools(IAgentBank bank)
{
    private const string TypeHelp = "Text, Picture, PictureSeries, Musical, Video or Choice", LevelHelp = "1-5 in a round topic, 6 in a final topic";

    [McpServerTool(Name = "bank_overview", Title = "Topics of the bank", ReadOnly = true, OpenWorld = false)]
    [Description("All topics of the question bank with their Ids, how many questions they have and which levels lack one.")]
    public Task<IReadOnlyList<AgentTopic>> OverviewAsync(
        [Description("Only topics in this language, for example \"ru\"")] string? lang = null,
        [Description("Only round topics that lack a question for some level")] bool onlyIncomplete = false) => bank.GetTopicsAsync(lang, onlyIncomplete);

    [McpServerTool(Name = "find_questions", Title = "Find questions", ReadOnly = true, OpenWorld = false)]
    [Description("Questions of the bank with their answers, 50 at a time: call again with a larger offset for the rest.")]
    public Task<AgentPage> FindAsync(
        [Description("A part of the question, the answer or the name of the topic")] string? text = null,
        [Description("Only this topic")] int? topicId = null,
        [Description("Only questions that need a picture, a sound or a video and have none")] bool onlyWithoutMedia = false,
        [Description("Only questions no game has opened yet")] bool onlyNeverPlayed = false,
        [Description("How many to skip")] int offset = 0) => bank.FindAsync(new AgentSearch(text, topicId, onlyWithoutMedia, onlyNeverPlayed, offset));

    [McpServerTool(Name = "check_question", Title = "Check a question", ReadOnly = true, OpenWorld = false)]
    [Description("What keeps a question from being stored, and which questions of the bank are the same or alike. Changes nothing.")]
    public Task<AgentCheck> CheckAsync(
        [Description("Id of an existing topic, from bank_overview")] int topicId,
        [Description(TypeHelp)] QuestionType type,
        [Description(LevelHelp)] int level,
        string text,
        string answer,
        [Description("The question this is a new text of; leave out for a new question")] int? questionId = null) =>
        bank.CheckAsync(new AgentQuestion(topicId, type, level, text, answer), questionId);

    [McpServerTool(Name = "check_set", Title = "Check a CSV set", ReadOnly = true, OpenWorld = false)]
    [Description("What an import of a CSV set would do: errors with their lines, new and known questions. Changes nothing; the user imports the file on "
        + "the screen «Импорт». Files in the folder media beside the CSV are not seen here, so \"no media\" warnings may be wrong.")]
    public Task<AgentSetCheck> CheckSetAsync(
        [Description("The whole file, header included")] string csv,
        [Description("The language of its questions, for example \"ru\"")] string lang) => bank.CheckSetAsync(csv, lang);
}
