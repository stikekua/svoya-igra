using System.Collections.Concurrent;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.Services;

/// <summary>The bank as it was read last and which of its questions lack media; one for all screens.</summary>
public sealed class BankState(IQuestionBankService bank, IMultimediaStore store, ErrorStripViewModel errors)
{
    private int _check;
    private readonly Dictionary<int, BankQuestionDto> _switched = []; // questions changed since the bank was asked for
    private readonly Dictionary<int, bool> _changed = []; // questions changed while a check runs: does it lack media now

    public IReadOnlyList<BankTopicDto> Topics { get; private set; } = [];

    public IEnumerable<BankQuestionDto> Questions => Topics.SelectMany(t => t.Questions);

    /// <summary>Ids of the questions without a file the game can show; null while the check runs and after it failed.</summary>
    public IReadOnlySet<int>? WithoutMedia { get; private set; }

    public bool MediaCheckFailed { get; private set; }

    /// <summary>The check of the media has ended, well or not.</summary>
    public event Action? MediaChecked;

    /// <summary>A question got other files.</summary>
    public event Action<BankQuestionDto>? QuestionChanged;

    /// <summary>The check that runs; nobody has to wait for it.</summary>
    public Task MediaCheck { get; private set; } = Task.CompletedTask;

    /// <summary>Reads the bank and starts the check of its media.</summary>
    public async Task LoadAsync()
    {
        _changed.Clear();
        _switched.Clear();
        Topics = await bank.GetBankAsync();
        foreach (var question in _switched.Values.ToList()) Replace(question); // changed after it was read
        WithoutMedia = null;
        MediaCheckFailed = false;
        MediaCheck = CheckMediaAsync(++_check, Questions.Where(q => QuestionFiles.NeedsQuestionFile(q.Type)).ToList());
    }

    /// <summary>The question was switched to other media, which are these files.</summary>
    public void SetMedia(BankQuestionDto question, IReadOnlyList<MediaFile> files)
    {
        var lacks = QuestionFiles.NeedsQuestionFile(question.Type) && QuestionFiles.Shown(question.Type, MultimediaForEnum.Question,
            files.Where(f => f.For == MultimediaForEnum.Question).Select(f => (f.Name, f.Kind))).Count == 0;
        _changed[question.Id] = lacks;
        if (WithoutMedia != null) WithoutMedia = WithoutMedia.Where(id => id != question.Id).Concat(lacks ? [question.Id] : Array.Empty<int>()).ToHashSet();
        _switched[question.Id] = question;
        Replace(question);
        QuestionChanged?.Invoke(question);
    }

    private void Replace(BankQuestionDto question) => Topics = Topics.Select(t => t.Id != question.TopicId ? t
        : t with { Questions = t.Questions.Select(q => q.Id == question.Id ? q with { MultimediaId = question.MultimediaId } : q).ToList() }).ToList();

    private async Task CheckMediaAsync(int check, IReadOnlyList<BankQuestionDto> questions)
    {
        IReadOnlySet<int>? without = null;
        Exception? failure = null;
        try
        {
            // Off this thread: a store on a disk answers at once and would do all of it right here.
            without = await Task.Run(() => FindWithoutMediaAsync(questions));
        }
        catch (Exception e)
        {
            failure = e;
        }
        if (check != _check) return; // the bank was read again meanwhile
        WithoutMedia = without == null ? null
            : without.Where(id => !_changed.ContainsKey(id)).Concat(_changed.Where(c => c.Value).Select(c => c.Key)).ToHashSet();
        MediaCheckFailed = failure != null;
        if (failure != null) errors.ShowError($"Медиа не проверены: {failure.GetBaseException().Message}");
        MediaChecked?.Invoke();
    }

    private async Task<IReadOnlySet<int>> FindWithoutMediaAsync(IReadOnlyList<BankQuestionDto> questions)
    {
        var files = new ConcurrentDictionary<string, IReadOnlyList<(string Name, MediaType Kind)>>();
        await Parallel.ForEachAsync(questions.Select(q => q.MultimediaId?.ToLowerInvariant()).OfType<string>().Distinct(),
            new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (id, ct) =>
                files[id] = (await store.ListAsync(id, ct)).Where(f => f.For == MultimediaForEnum.Question)
                    .Select(f => (f.Name, QuestionMedia.KindOf(f.Name))).ToList());
        return questions.Where(q => q.MultimediaId == null
                || QuestionFiles.Shown(q.Type, MultimediaForEnum.Question, files[q.MultimediaId.ToLowerInvariant()]).Count == 0)
            .Select(q => q.Id).ToHashSet();
    }
}

public static class BankCounts
{
    /// <summary>How many of the levels 1–5 have a question.</summary>
    public static int LevelsWithQuestions(BankTopicDto topic) =>
        topic.Questions.Select(q => (int)q.Difficulty).Where(l => l is >= 1 and <= BoardRules.LevelsCount).Distinct().Count();

    /// <summary>A round topic that cannot fill its row of the board.</summary>
    public static bool IsIncomplete(BankTopicDto topic) =>
        topic.Difficulty == TopicDifficulty.Round && LevelsWithQuestions(topic) < BoardRules.LevelsCount;

    public static string KindName(TopicDifficulty kind) => kind == TopicDifficulty.Final ? "финал" : "раунд";

    /// <summary>"1 вопрос", "3 вопроса", "11 вопросов".</summary>
    public static string Questions(int count) => $"{count} " + (count % 100 is >= 11 and <= 14 ? "вопросов" : (count % 10) switch
    {
        1 => "вопрос",
        2 or 3 or 4 => "вопроса",
        _ => "вопросов",
    });

    /// <summary>What the question costs in the first round.</summary>
    public static string PriceOf(QuestionDifficulty level) =>
        level == QuestionDifficulty.LevelFinal ? "финал" : BoardRules.Price(1, (int)level).ToString();

    public static string TypeName(QuestionType type) => type switch
    {
        QuestionType.Text => "Текст",
        QuestionType.Picture => "Картинка",
        QuestionType.PictureSeries => "Серия картинок",
        QuestionType.Musical => "Музыка",
        QuestionType.Video => "Видео",
        QuestionType.Choice => "С вариантами",
        _ => type.ToString(),
    };
}
