using System.ComponentModel;
using ModelContextProtocol.Server;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Agents;

/// <summary>The commands of the agents. They decide nothing: every rule is behind <see cref="IAgentBank"/>.</summary>
[McpServerToolType]
public sealed class BankTools(IAgentBank bank)
{
    private const string TypeHelp = "Text, Picture, PictureSeries, Musical, Video or Choice", LevelHelp = "1-5 in a round topic, 6 in a final topic",
        FilesHelp = "Files on this PC, by their full paths; they are copied at once. An answer can have one picture, sound or video whatever the question is. "
            + "A question has one of the kind of its type, a PictureSeries up to 4 pictures in the order given, a Text none.";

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

    [McpServerTool(Name = "draft_question", Title = "Propose a new question", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Leaves a new question as a draft in the program, with its files. Nothing is stored: the user looks at it, may change it, and saves it or throws "
        + "it away. Name either topicId or newTopic. A new topic comes into the bank with the first of its questions the user saves; for its next questions "
        + "use the negative topicId of the answer, or the same newTopic again.")]
    public Task<AgentDraft> DraftQuestionAsync(
        [Description(TypeHelp)] QuestionType type,
        [Description(LevelHelp)] int level,
        string text,
        string answer,
        [Description("Id of a topic, from bank_overview or from an earlier draft")] int? topicId = null,
        [Description("A topic the bank does not have; if it has one of this name, language and kind, the question goes there")] AgentNewTopic? newTopic = null,
        [Description(FilesHelp)] AgentFile[]? files = null)
    {
        if (topicId.HasValue == (newTopic != null)) throw new AgentRefusedException("Нужно одно из двух: topicId или newTopic");
        return bank.DraftNewAsync(new AgentQuestion(topicId ?? 0, type, level, text, answer), newTopic, files ?? []);
    }

    [McpServerTool(Name = "draft_change", Title = "Propose a change of a question", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Leaves a changed question of the bank as a draft, or changes a draft you left before. Name only what changes. Refused while the user is "
        + "writing in the same question or has your draft open. Nothing is stored until the user saves it.")]
    public Task<AgentDraft> DraftChangeAsync(
        [Description("Id of the question, or the negative Id of your draft")] int id,
        [Description("The version from find_questions; not needed for a negative Id")] string? version = null,
        [Description(TypeHelp)] QuestionType? type = null,
        [Description(LevelHelp)] int? level = null,
        string? text = null,
        string? answer = null,
        [Description(FilesHelp + " They replace the files of that place; the other place keeps its own.")] AgentFile[]? files = null) =>
        bank.DraftChangeAsync(id, version, new AgentChange(type, level, text, answer), files ?? []);

    [McpServerTool(Name = "list_drafts", Title = "Your drafts that wait", ReadOnly = true, OpenWorld = false)]
    [Description("Drafts of agents the user has not looked at yet. One that is missing was saved, thrown away or taken over by the user.")]
    public Task<IReadOnlyList<AgentDraft>> ListDraftsAsync() => bank.GetDraftsAsync();
}
