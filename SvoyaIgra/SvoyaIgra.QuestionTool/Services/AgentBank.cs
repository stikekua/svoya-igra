using System.IO;
using System.Text;
using SvoyaIgra.Agents;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.Services;

/// <summary>Answers the agents with what the screens show: the same bank, the same rules. Writes nothing to the bank.</summary>
public sealed class AgentBank(BankState bank, QuestionEditViewModel edit, SetImporter importer, DraftMedia drafts, IUiThread ui) : IAgentBank
{
    public const int PageSize = 50;
    public const long MaxFileBytes = 200L * 1024 * 1024;

    /// <summary>For the question that is being checked; those of the bank have positive Ids, drafts negative ones.</summary>
    private const int CheckedId = 0;

    private Task? _reading;

    public Task<IReadOnlyList<AgentTopic>> GetTopicsAsync(string? lang, bool onlyIncomplete) => OnBankAsync<IReadOnlyList<AgentTopic>>(() =>
    {
        if (!string.IsNullOrWhiteSpace(lang)) CheckLang(lang);
        return edit.NewTopics.Where(t => t.Name.Length > 0).Concat(bank.Topics).Where(t => string.IsNullOrWhiteSpace(lang) || t.Lang == lang).Where(t => !onlyIncomplete || BankCounts.IsIncomplete(t))
            .Select(t => new AgentTopic(t.Id, t.Name, t.Lang, t.Difficulty.ToString(), RoundsOf(t), t.Questions.Count, MissingLevels(t))).ToList();
    });

    public Task<AgentPage> FindAsync(AgentSearch search) => OnBankAsync(() =>
    {
        if (search.OnlyWithoutMedia && bank.WithoutMedia == null)
            throw new AgentRefusedException(bank.MediaCheckFailed ? "Медиа не проверены: хранилище не отвечает" : "Медиа ещё проверяются, спросите чуть позже");
        var topicId = search.TopicId is { } id ? TopicOf(id).Id : (int?)null;
        if (topicId < 0) throw new AgentRefusedException("Этой темы ещё нет в базе: её вопросы показывает list_drafts");
        var text = search.Text?.Trim() ?? "";
        bool Has(string where) => where.Contains(text, StringComparison.CurrentCultureIgnoreCase);

        var found = bank.Topics.Where(t => topicId == null || t.Id == topicId).SelectMany(t => t.Questions
            .Where(q => text.Length == 0 || Has(q.Text) || Has(q.Answer) || Has(t.Name))
            .Where(q => !search.OnlyWithoutMedia || bank.WithoutMedia!.Contains(q.Id))
            .Where(q => !search.OnlyNeverPlayed || !bank.WasPlayed(q.Id)).Select(q => (Topic: t, Question: q))).ToList();
        var offset = Math.Max(0, search.Offset);
        return new AgentPage(found.Count, offset, found.Skip(offset).Take(PageSize).Select(f => RowOf(f.Topic, f.Question)).ToList());
    });

    public async Task<AgentCheck> CheckAsync(AgentQuestion question, int? questionId)
    {
        var (problems, topics, lang) = await OnBankAsync(() =>
        {
            var topic = TopicOf(question.TopicId);
            return (ProblemsOf(topic, question), bank.Topics, topic.Lang);
        });
        return new AgentCheck(problems, await Task.Run(() => FindAlike(topics, question, questionId, lang)));
    }

    public async Task<AgentSetCheck> CheckSetAsync(string csv, string lang)
    {
        CheckLang(lang);
        var set = CsvSetReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(csv)));
        // Only what the store has: the folder beside the file is not known here.
        var files = await importer.ListFilesAsync(set, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()));
        var topics = await OnBankAsync(() => bank.Topics);
        var plan = ImportPlan.Build(set, topics, lang, files, new Dictionary<string, int?>());
        return new AgentSetCheck(plan.CanImport, plan.NewQuestions, plan.Updated, plan.Topics.Sum(t => t.Existing),
            plan.Problems.Select(p => new AgentSetProblem(p.Line, p.IsError, p.Topic, p.Message)).ToList());
    }

    public async Task<AgentDraft> DraftNewAsync(AgentQuestion question, AgentNewTopic? newTopic, IReadOnlyList<AgentFile> files)
    {
        var sources = await CheckedAsync(files);
        return await OnBankAsync(async () =>
        {
            CheckType(question.Type);
            var topicId = newTopic == null ? question.TopicId
                : edit.ProposeTopic(newTopic.Name ?? "", newTopic.Lang ?? "", newTopic.IsFinal ? TopicDifficulty.Final : TopicDifficulty.Round, RoundsOf(newTopic.Rounds));
            TopicOf(topicId);
            return await DraftOfAsync(await edit.ProposeNewAsync(topicId, question.Type, (QuestionDifficulty)question.Level, question.Text, question.Answer, sources));
        });
    }

    public async Task<AgentDraft> DraftChangeAsync(int id, string? version, AgentChange change, IReadOnlyList<AgentFile> files)
    {
        var sources = await CheckedAsync(files);
        return await OnBankAsync(async () =>
        {
            if (change.Type is { } type) CheckType(type);
            if (bank.Find(id) is { } stored && VersionOf(stored) != version)
                throw new AgentRefusedException(string.IsNullOrWhiteSpace(version) ? "Нужна version вопроса из find_questions" : "Вопрос с тех пор изменился: прочитайте его ещё раз");
            return await DraftOfAsync(await edit.ProposeChangeAsync(id, change.Type, (QuestionDifficulty?)change.Level, change.Text, change.Answer, sources));
        });
    }

    public Task<IReadOnlyList<AgentDraft>> GetDraftsAsync() => OnBankAsync<IReadOnlyList<AgentDraft>>(async () =>
    {
        var waiting = new List<AgentDraft>();
        foreach (var draft in edit.AgentDrafts.ToList()) waiting.Add(await DraftOfAsync(draft));
        return waiting;
    });

    private async Task<AgentDraft> DraftOfAsync(BankQuestionDto q) => new(q.Id, q.TopicId, edit.FindTopic(q.TopicId)?.Name ?? "", q.Type, (int)q.Difficulty, q.Text, q.Answer,
        edit.DraftFilesOf(q.Id) is { } id ? (await drafts.Files.ListAsync(id)).Select(f => $"{f.For}/{f.Name}").ToList() : []);

    /// <summary>
    /// Only a file on a disk of this PC: a path on the network would sign the user in there. What it may be is decided by
    /// <see cref="QuestionFiles"/> when it is copied. The path itself is in no message.
    /// </summary>
    private static Task<IReadOnlyList<SourceFile>> CheckedAsync(IReadOnlyList<AgentFile> files) => Task.Run<IReadOnlyList<SourceFile>>(() => files.Select(file =>
    {
        var path = (file.Path ?? "").Trim();
        if (!Enum.IsDefined(file.Place)) throw new AgentRefusedException("Место файла: Question или Answer");
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/')) throw new AgentRefusedException("Нужен полный путь к файлу на этом компьютере, например C:\\Папка\\answer.jpg");
        if (new DriveInfo(path[..1]).DriveType == DriveType.Network) throw new AgentRefusedException("Файл лежит на сетевом диске: скопируйте его на этот компьютер");
        var name = Path.GetFileName(path);
        var info = new FileInfo(path);
        if (!info.Exists) throw new AgentRefusedException($"Файла нет: {name}");
        if (info.Length == 0) throw new AgentRefusedException($"Файл пустой: {name}");
        if (info.Length > MaxFileBytes) throw new AgentRefusedException($"Файл больше {MaxFileBytes / 1024 / 1024} МБ: {name}");
        return new SourceFile(file.Place, info.FullName);
    }).ToList());

    private Task<T> OnBankAsync<T>(Func<T> read) => OnBankAsync(() => Task.FromResult(read()));

    private Task<T> OnBankAsync<T>(Func<Task<T>> read) => ui.RunAsync(async () =>
    {
        // Two agents that ask at once wait for one reading.
        if (!bank.IsRead) await (_reading is { IsFaulted: false } running ? running : _reading = bank.LoadAsync());
        try
        {
            return await read();
        }
        catch (Exception e) when (e is BankRuleException or MediaRefusedException)
        {
            throw new AgentRefusedException(e.Message);
        }
    });

    private BankTopicDto TopicOf(int id) => edit.FindTopic(id) ?? throw new AgentRefusedException($"Темы {id} нет в базе");

    private static void CheckLang(string lang)
    {
        if (!Language.SupportedLangs.Contains(lang)) throw new AgentRefusedException($"Языка «{lang}» нет, есть {string.Join(", ", Language.SupportedLangs)}");
    }

    private static void CheckType(QuestionType type)
    {
        if (!Enum.IsDefined(type)) throw new AgentRefusedException($"Типа вопроса «{type}» нет");
    }

    private static IReadOnlyList<string> ProblemsOf(BankTopicDto topic, AgentQuestion question)
    {
        CheckType(question.Type);
        return QuestionCheck.ProblemsOf(topic.Difficulty, question.Type, (QuestionDifficulty)question.Level, question.Text, question.Answer);
    }

    /// <summary>The digits of the number are the rounds: [2, 3] is 23.</summary>
    private static TopicRounds RoundsOf(IReadOnlyList<int>? rounds)
    {
        var chosen = (rounds ?? []).Distinct().Order().ToList();
        return Enum.GetValues<TopicRounds>().Cast<TopicRounds?>().FirstOrDefault(r => chosen.SequenceEqual(r == TopicRounds.Any ? [] : AllRounds.Where(n => TopicRoundRules.Fits(r!.Value, n))))
            ?? throw new AgentRefusedException($"Таких раундов у темы не бывает: {string.Join(", ", chosen)}");
    }

    private static readonly IEnumerable<int> AllRounds = Enumerable.Range(1, BoardRules.RoundsCount);

    private static IReadOnlyList<int> RoundsOf(BankTopicDto topic) => topic.Rounds == TopicRounds.Any ? []
        : Enumerable.Range(1, BoardRules.RoundsCount).Where(r => TopicRoundRules.Fits(topic.Rounds, r)).ToList();

    private static IReadOnlyList<int> MissingLevels(BankTopicDto topic) =>
        (topic.Difficulty == TopicDifficulty.Final ? [BoardRules.FinalLevel] : Enumerable.Range(1, BoardRules.LevelsCount))
        .Except(topic.Questions.Select(q => (int)q.Difficulty)).ToList();

    private AgentQuestionRow RowOf(BankTopicDto topic, BankQuestionDto q) => new(q.Id, topic.Id, topic.Name, q.Type, (int)q.Difficulty, q.Text, q.Answer,
        VersionOf(q), bank.WithoutMedia?.Contains(q.Id), bank.UsesOf(q.Id).Count(u => u.Use.PlayedAt != null), edit.HasDraft(q.Id));

    private static string VersionOf(BankQuestionDto q) => QuestionKey.Fingerprint(q.Type, q.Difficulty, q.Text, q.Answer);

    private static IReadOnlyList<AgentTwin> FindAlike(IReadOnlyList<BankTopicDto> topics, AgentQuestion question, int? questionId, string lang)
    {
        var others = topics.SelectMany(t => t.Questions.Select(q => (Topic: t, Question: q))).Where(o => o.Question.Id != questionId).ToDictionary(o => o.Question.Id);
        var key = QuestionKey.Of(question.Text, question.Answer);
        AgentTwin Twin(int id, string why) => new(id, others[id].Topic.Name, (int)others[id].Question.Difficulty, others[id].Question.Text, others[id].Question.Answer, why);

        var same = others.Values.Where(o => QuestionKey.Of(o.Question.Text, o.Question.Answer) == key).Select(o => o.Question.Id).ToHashSet();
        List<BankItem> items = [.. others.Values.Select(o => new BankItem(o.Question.Id, o.Topic.Lang, o.Question.Type, o.Question.Text, o.Question.Answer)),
            new(CheckedId, lang, question.Type, question.Text, question.Answer)];
        return [.. same.Select(id => Twin(id, "same question")), .. SimilarQuestions.Find(items).GetValueOrDefault(CheckedId, []).Where(s => !same.Contains(s.Id))
            .Select(s => Twin(s.Id, s.Reason == SimilarReason.Answer ? "same answer" : "similar text"))];
    }
}
