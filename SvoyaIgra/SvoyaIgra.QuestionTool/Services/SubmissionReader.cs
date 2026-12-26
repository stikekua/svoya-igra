using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.Services;

/// <param name="MediaFailure">Why the files of the bot could not be listed; null: they were.</param>
public sealed record SubmissionReading(IReadOnlyList<BotTopic> Topics, IReadOnlyDictionary<Guid, SubmissionFiles> Files, IReadOnlyDictionary<Guid, IReadOnlyList<string>> Similar,
    string? MediaFailure)
{
    public IReadOnlyList<string> SimilarTo(Guid questionId) => Similar.TryGetValue(questionId, out var similar) ? similar : [];
}

/// <summary>What the bot has, with what the program notices about it: one for the screen and for the agents.</summary>
public sealed class SubmissionReader(ISubmissionService submissions, BotMedia botMedia)
{
    public bool IsConfigured => submissions.IsConfigured;

    /// <summary>Only the topics, from the bot itself.</summary>
    public Task<IReadOnlyList<BotTopic>> TopicsAsync() => Task.Run(submissions.ReadAsync);

    public async Task<SubmissionReading> ReadAsync(IReadOnlyList<BankTopicDto> bank)
    {
        var topics = await TopicsAsync();
        var (folders, problem, failure) = await ListMediaAsync(topics);
        return new SubmissionReading(topics, topics.SelectMany(t => t.Questions).ToDictionary(q => q.Id, q => FilesOf(q, folders, problem)),
            await Task.Run(() => FindSimilar(topics, bank)), failure);
    }

    /// <summary>All folders of the bot at once. Without them its questions are shown all the same.</summary>
    private async Task<(IReadOnlyDictionary<string, StoredFolder> Folders, string Problem, string? Failure)> ListMediaAsync(IReadOnlyList<BotTopic> topics)
    {
        var none = new Dictionary<string, StoredFolder>();
        if (botMedia.Store is not { } store) return (none, botMedia.Problem, null);
        if (!topics.SelectMany(t => t.Questions).SelectMany(SubmissionCheck.FilesOf).Any()) return (none, "", null);
        try
        {
            return ((await Task.Run(() => store.ListFoldersAsync())).GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First()), "", null);
        }
        catch (Exception e)
        {
            return (none, "медиа бота не читаются", e.GetBaseException().Message);
        }
    }

    private static SubmissionFiles FilesOf(BotQuestion q, IReadOnlyDictionary<string, StoredFolder> folders, string mediaProblem)
    {
        string ProblemOf(BotFile? file, string what) => file == null ? ""
            : mediaProblem.Length > 0 ? mediaProblem
            : folders.TryGetValue(file.MultimediaId, out var folder) && folder.Files.Contains((file.For, file.Name)) ? "" : $"{what} нет в хранилище бота";
        return new SubmissionFiles(ProblemOf(q.File, "файла"), ProblemOf(q.AnswerFile, "файла ответа"));
    }

    /// <summary>For every question of the bot: those of the bank and of the bot like it.</summary>
    private static Dictionary<Guid, IReadOnlyList<string>> FindSimilar(IReadOnlyList<BotTopic> topics, IReadOnlyList<BankTopicDto> bankTopics)
    {
        var inBank = bankTopics.SelectMany(t => t.Questions.Select(q => (Topic: t, Question: q))).ToDictionary(x => x.Question.Id);
        // An accepted one is in the bank and found there. The Ids of the others are negative.
        var sent = topics.Where(t => t.State != TopicState.Accepted).SelectMany(t => t.Questions.Select(q => (Topic: t, Question: q))).ToList();
        var items = inBank.Values.Select(x => new BankItem(x.Question.Id, x.Topic.Lang, x.Question.Type, x.Question.Text, x.Question.Answer))
            .Concat(sent.Select((x, i) => new BankItem(-i - 1, x.Topic.Lang, x.Question.Type, x.Question.Text ?? "", x.Question.Answer))).ToList();
        var found = SimilarQuestions.Find(items);
        var names = new Dictionary<Guid, IReadOnlyList<string>>();
        for (var i = 0; i < sent.Count; i++)
        {
            if (!found.TryGetValue(-i - 1, out var similar)) continue;
            names[sent[i].Question.Id] = similar.Select(s =>
            {
                if (s.Id > 0) return $"{inBank[s.Id].Topic.Name} · {BankCounts.PriceOf(inBank[s.Id].Question.Difficulty)}: {inBank[s.Id].Question.Text} ({inBank[s.Id].Question.Answer})";
                var (topic, other) = sent[-s.Id - 1];
                return $"бот, {topic.Name} · {BankCounts.PriceOf((QuestionDifficulty)other.Level)}: {other.Text} ({other.Answer})";
            }).ToList();
        }
        return names;
    }
}

public static class SubmissionCheck
{
    public static IEnumerable<BotFile> FilesOf(BotQuestion question) => new[] { question.File, question.AnswerFile }.OfType<BotFile>();

    public static bool IsWaiting(TopicState state) => state is TopicState.Submitted or TopicState.InReview;

    /// <summary>The reviewer has not said anything about it, or its author has changed it since.</summary>
    public static bool IsOpen(BotQuestion question) => question.Mark is QuestionMark.None or QuestionMark.Fixed;

    public static Correction AsSent(BotQuestion q) => new(q.Type, (QuestionDifficulty)q.Level, q.Text ?? "", q.Answer);

    /// <summary>As it is now: with what the reviewer has corrected.</summary>
    public static Correction NowOf(BotQuestion q) => q.Correction ?? AsSent(q);

    /// <summary>Changes with the type, level, text, answer or files.</summary>
    public static string VersionOf(BotQuestion q)
    {
        var now = NowOf(q);
        string NameOf(BotFile? file) => file == null ? "" : $"{file.MultimediaId}/{file.Name}";
        return QuestionKey.Fingerprint(now.Type, now.Level, now.Text, now.Answer) + QuestionKey.Fingerprint(now.Type, now.Level, NameOf(q.File), NameOf(q.AnswerFile));
    }

    /// <summary>Why the bank cannot take the question with these texts.</summary>
    public static IReadOnlyList<string> ProblemsOf(Correction now, BotQuestion question, SubmissionFiles files)
    {
        var problems = QuestionCheck.ProblemsOf(TopicDifficulty.Round, now.Type, now.Level, now.Text, now.Answer).ToList();
        if (QuestionFiles.MaxFiles(now.Type, MultimediaForEnum.Question) > 0)
        {
            if (files.QuestionProblem.Length > 0) problems.Add(files.QuestionProblem);
            else if (question.File == null && QuestionFiles.NeedsQuestionFile(now.Type)) problems.Add("в боте нет файла вопроса");
            if (question.File is { } file && !QuestionFiles.Accepts(now.Type, MultimediaForEnum.Question, QuestionMedia.KindOf(file.Name)))
                problems.Add($"файл {file.Name} не подходит к этому типу вопроса");
        }
        if (question.AnswerFile is { } answer && !QuestionFiles.Accepts(now.Type, MultimediaForEnum.Answer, QuestionMedia.KindOf(answer.Name)))
            problems.Add($"игра не покажет файл ответа {answer.Name}");
        return problems;
    }
}
