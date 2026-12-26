using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.ViewModel;

/// <summary>The media of the Telegram bot; null: not configured. Only read.</summary>
public sealed record BotMedia(IMultimediaStore? Store);

public enum SubmissionFilter { Waiting, Approved, Rejected, All }

/// <summary>Questions people sent to the Telegram bot: they are looked at, corrected and go to the bank, or are rejected.</summary>
public partial class SubmissionsViewModel(ISubmissionService submissions, BotMedia botMedia, QuestionMedia media, BankState bank, INavigator navigator, ErrorStripViewModel errors)
    : ScreenViewModel(errors)
{
    /// <summary>What a question of the bot can be: it sends pictures and videos, and options are written in the text.</summary>
    public static IReadOnlyList<Option<QuestionType>> AllTypes { get; } = new[] { QuestionType.Text, QuestionType.Choice, QuestionType.Picture, QuestionType.Video }
        .Select(t => new Option<QuestionType>(t, BankCounts.TypeName(t))).ToList();

    public static IReadOnlyList<Option<QuestionDifficulty>> AllLevels { get; } = Enumerable.Range(1, BoardRules.LevelsCount)
        .Select(l => new Option<QuestionDifficulty>((QuestionDifficulty)l, BankCounts.PriceOf((QuestionDifficulty)l))).ToList();

    private IReadOnlyList<SubmissionTopic> _all = [];

    public IReadOnlyList<Option<QuestionType>> Types => AllTypes;
    public IReadOnlyList<Option<QuestionDifficulty>> Levels => AllLevels;

    public IReadOnlyList<Option<SubmissionFilter>> Filters { get; } =
        [new(SubmissionFilter.Waiting, "Ждут проверки"), new(SubmissionFilter.Approved, "Одобренные"), new(SubmissionFilter.Rejected, "Отклонённые"), new(SubmissionFilter.All, "Все")];

    private Option<SubmissionFilter>? _show;

    public Option<SubmissionFilter> Show
    {
        get => _show ?? Filters[0];
        set
        {
            if (value != null && SetProperty(ref _show, value)) Filter();
        }
    }

    [ObservableProperty]
    private IReadOnlyList<SubmissionTopic> _topics = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(HasSelected))]
    private SubmissionRow? _selected;

    /// <summary>The topic of the selected question.</summary>
    public SubmissionTopic? Current => Selected?.Topic;

    public bool HasSelected => Selected != null;

    /// <summary>The file of the question and that of the answer.</summary>
    [ObservableProperty]
    private IReadOnlyList<ShownFile> _files = [];

    [ObservableProperty]
    private string _status = "";

    /// <summary>What the last approval did.</summary>
    [ObservableProperty]
    private string _result = "";

    public ConfirmationViewModel Confirmation { get; } = new();

    public Task Loading { get; private set; } = Task.CompletedTask;

    public bool IsConfigured => submissions.IsConfigured;

    public string Hint => IsConfigured ? "" : "Этот компьютер не знает, где бот. Впишите в .env строку ConnectionStrings__SibotDbContext (PostgreSQL бота, "
        + "роль только на чтение), а для картинок и видео SibotMedia__Provider, SibotMedia__RootPath (папка для копий) и SibotMedia__S3__ServiceUrl, Bucket, AccessKey, "
        + "SecretKey, потом запустите программу снова.";

    public override Task OpenAsync() => RunAsync(LoadAsync);

    private async Task LoadAsync()
    {
        if (!IsConfigured) return;
        Confirmation.Cancel();
        await bank.LoadAsync();
        var topics = await Task.Run(submissions.GetAsync);
        var (folders, mediaProblem) = await ListMediaAsync(topics);
        var similar = await Task.Run(() => FindSimilar(topics, bank.Topics));

        var bankTopics = bank.Topics.ToDictionary(t => t.Id, t => t.Name);
        var (oldTopics, oldRows) = (_all.ToDictionary(t => t.Topic.Id), _all.SelectMany(t => t.Rows).ToDictionary(r => r.Source.Question.Id));
        _all = topics.Select(source =>
        {
            var topic = new SubmissionTopic(source, bank.Topics, bank.Authors);
            if (oldTopics.TryGetValue(topic.Topic.Id, out var oldTopic)) topic.TakeFrom(oldTopic);
            topic.Rows = source.Questions.Select(q =>
            {
                var inBank = q.BankQuestionId is { } id ? bank.Find(id) : null;
                var files = FilesOf(q, inBank, folders, mediaProblem);
                var status = q.Status == SubmissionStatus.Rejected && IsNewer(q, folders) || q.Status == SubmissionStatus.Approved && inBank != null && IsNewer(q, folders)
                    ? SubmissionStatus.Changed : q.Status;
                var row = new SubmissionRow(topic, q, status, inBank, inBank == null ? "" : bankTopics[inBank.TopicId], files, similar.GetValueOrDefault(q.Question.Id, []));
                if (oldRows.TryGetValue(q.Question.Id, out var oldRow)) row.TakeFrom(oldRow);
                row.PropertyChanged += OnEdited;
                return row;
            }).ToList();
            topic.PropertyChanged += OnEdited;
            return topic;
        }).ToList();
        Filter();
    }

    private static IEnumerable<BotFile> FilesOf(BotQuestion question) => new[] { question.File, question.AnswerFile }.OfType<BotFile>();

    /// <summary>All folders of the bot at once. Without them its questions are shown all the same.</summary>
    private async Task<(IReadOnlyDictionary<string, StoredFolder> Folders, string Problem)> ListMediaAsync(IReadOnlyList<SubmittedTopic> topics)
    {
        var none = new Dictionary<string, StoredFolder>();
        if (botMedia.Store is not { } store) return (none, "медиа бота не настроены (SibotMedia в .env)");
        if (!topics.SelectMany(t => t.Questions).SelectMany(q => FilesOf(q.Question)).Any()) return (none, "");
        try
        {
            return ((await Task.Run(() => store.ListFoldersAsync())).GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First()), "");
        }
        catch (Exception e)
        {
            Errors.ShowError($"Медиа бота не читаются: {e.GetBaseException().Message}");
            return (none, "медиа бота не читаются");
        }
    }

    /// <summary>A replaced file keeps its name, and the bot does not say that it was replaced: only the date of the file does.</summary>
    private static bool IsNewer(SubmittedQuestion q, IReadOnlyDictionary<string, StoredFolder> folders) =>
        q.ReviewedAt is { } at && FilesOf(q.Question).Any(f => folders.TryGetValue(f.MultimediaId, out var folder) && folder.LastModifiedUtc > at);

    private static SubmissionFiles FilesOf(SubmittedQuestion q, BankQuestionDto? inBank, IReadOnlyDictionary<string, StoredFolder> folders, string mediaProblem)
    {
        string ProblemOf(BotFile? file, string what) => file == null ? ""
            : mediaProblem.Length > 0 ? mediaProblem
            : folders.TryGetValue(file.MultimediaId, out var folder) && folder.Files.Contains((file.For, file.Name)) ? "" : $"{what} нет в хранилище бота";
        return new SubmissionFiles(ProblemOf(q.Question.File, "файла"), ProblemOf(q.Question.AnswerFile, "файла ответа"),
            inBank == null || inBank.MultimediaId == null || IsNewer(q, folders));
    }

    /// <summary>For every question of the bot: those of the bank and of the bot like it.</summary>
    private static Dictionary<Guid, IReadOnlyList<string>> FindSimilar(IReadOnlyList<SubmittedTopic> topics, IReadOnlyList<BankTopicDto> bankTopics)
    {
        var inBank = bankTopics.SelectMany(t => t.Questions.Select(q => (Topic: t, Question: q))).ToDictionary(x => x.Question.Id);
        // What is in the bank already is found there. The Ids of the others are negative.
        var sent = topics.SelectMany(t => t.Questions.Select(q => (t.Topic, Source: q))).ToList();
        var items = inBank.Values.Select(x => new BankItem(x.Question.Id, x.Topic.Lang, x.Question.Type, x.Question.Text, x.Question.Answer))
            .Concat(sent.Select((x, i) => new BankItem(-i - 1, x.Topic.Lang, x.Source.Question.Type, x.Source.Question.Text ?? "", x.Source.Question.Answer))).ToList();
        var found = SimilarQuestions.Find(items);
        var names = new Dictionary<Guid, IReadOnlyList<string>>();
        for (var i = 0; i < sent.Count; i++)
        {
            if (!found.TryGetValue(-i - 1, out var similar)) continue;
            var own = sent[i].Source.BankQuestionId;
            names[sent[i].Source.Question.Id] = similar.Where(s => s.Id != own).Select(s =>
            {
                if (s.Id > 0) return $"{inBank[s.Id].Topic.Name} · {BankCounts.PriceOf(inBank[s.Id].Question.Difficulty)}: {inBank[s.Id].Question.Text} ({inBank[s.Id].Question.Answer})";
                var (topic, other) = sent[-s.Id - 1];
                if (other.BankQuestionId is { } id && inBank.ContainsKey(id)) return null;
                return $"бот, {topic.Name} · {BankCounts.PriceOf((QuestionDifficulty)other.Question.Level)}: {other.Question.Text} ({other.Question.Answer})";
            }).OfType<string>().ToList();
        }
        return names;
    }

    private void Filter()
    {
        var order = Topics.SelectMany(t => t.Shown).Select(r => r.Source.Question.Id).ToList();
        foreach (var topic in _all)
            topic.Shown = topic.Rows.Where(r => Show.Value switch
            {
                SubmissionFilter.Waiting => r.IsWaiting,
                SubmissionFilter.Approved => r.Status == SubmissionStatus.Approved,
                SubmissionFilter.Rejected => r.Status == SubmissionStatus.Rejected,
                _ => true,
            }).ToList();
        Topics = _all.Where(t => t.Shown.Count > 0).ToList();
        Status = $"Ждут проверки: {_all.SelectMany(t => t.Rows).Count(r => r.IsWaiting)}";
        // The same question, or the one that came after it: the user goes through them one by one.
        var rows = Topics.SelectMany(t => t.Shown).ToDictionary(r => r.Source.Question.Id);
        var at = Selected == null ? -1 : order.IndexOf(Selected.Source.Question.Id);
        Selected = at < 0 ? null : order.Skip(at).Concat(order.Take(at).Reverse()).Select(id => rows.GetValueOrDefault(id)).FirstOrDefault(r => r != null);
        OnEdited(null, null);
    }

    partial void OnSelectedChanged(SubmissionRow? oldValue, SubmissionRow? newValue)
    {
        if (oldValue != null) oldValue.IsSelected = false;
        if (newValue != null) newValue.IsSelected = true;
        Confirmation.Cancel();
        Files = [];
        Loading = newValue == null ? Task.CompletedTask : ShowFilesAsync(newValue);
        OnEdited(null, null);
    }

    private async Task ShowFilesAsync(SubmissionRow row)
    {
        if (botMedia.Store is not { } store) return;
        try
        {
            var files = await Task.Run(async () =>
            {
                var shown = new List<ShownFile>();
                foreach (var file in FilesOf(row.Source.Question).Where(f => f.MultimediaId.Length > 0))
                {
                    await store.ListAsync(file.MultimediaId); // otherwise an old copy may be shown for a replaced file
                    if (store.GetMultimediaPath(file.MultimediaId, file.For, file.Name) is { } path && System.IO.File.Exists(path))
                        shown.Add(new ShownFile(file.Name, path, QuestionMedia.KindOf(file.Name)));
                }
                return shown;
            });
            if (Selected == row) Files = files;
        }
        catch (Exception e)
        {
            if (Selected == row) Errors.Show(e);
        }
    }

    /// <summary>The questions of the current topic that need nobody's attention.</summary>
    private List<SubmissionRow> Ready => Current?.Rows.Where(r => CanApprove(r) && r.Files.AnswerProblem.Length == 0).ToList() ?? [];

    public string ApproveTopicLabel => Ready.Count == 0 ? "Одобрить тему" : $"Одобрить тему: {Ready.Count}";

    private static bool CanApprove(SubmissionRow row) => row.IsWaiting && row.Problems.Length == 0 && (row.IsUpdate || row.Topic.Problem.Length == 0);

    private void OnEdited(object? sender, PropertyChangedEventArgs? e)
    {
        if (e?.PropertyName is nameof(SubmissionRow.IsSelected) or nameof(SubmissionTopic.IsExpanded)) return;
        if (sender != null) Confirmation.Cancel(); // it was about what was there before
        OnPropertyChanged(nameof(ApproveTopicLabel));
        OnBusyChanged();
    }

    protected override void OnBusyChanged()
    {
        ApproveCommand.NotifyCanExecuteChanged();
        ApproveTopicCommand.NotifyCanExecuteChanged();
        RejectCommand.NotifyCanExecuteChanged();
        ReopenCommand.NotifyCanExecuteChanged();
        ShowInQuestionsCommand.NotifyCanExecuteChanged();
    }

    private bool CanApproveSelected() => !IsBusy && Selected is { } row && CanApprove(row);

    [RelayCommand(CanExecute = nameof(CanApproveSelected))]
    private Task ApproveAsync() => AskAndApproveAsync([Selected!]);

    private bool CanApproveTopic() => !IsBusy && Ready.Count > 0;

    [RelayCommand(CanExecute = nameof(CanApproveTopic))]
    private Task ApproveTopicAsync() => AskAndApproveAsync(Ready);

    private Task AskAndApproveAsync(IReadOnlyList<SubmissionRow> rows)
    {
        var topic = rows[0].Topic;
        var warnings = new List<string>();
        if (rows.Any(r => !r.IsUpdate) && topic is { Target.Value: { } topicId, Author.Value: { } authorId } && bank.OpenGamesSpoiledBy(authorId, topicId) is { Count: > 0 } games)
            warnings.Add($"{topic.Author.Name} играет в {string.Join(", ", games.Select(g => $"«{g.Name}»"))}, а тема стоит там на доске: с вопросом игрока её придётся заменить.");
        if (rows.FirstOrDefault(r => r.Files.AnswerProblem.Length > 0) is { } lacking) warnings.Add($"Ответ будет без файла: {lacking.Files.AnswerProblem}.");
        if (warnings.Count == 0) return StoreAsync(rows);
        Confirmation.Ask(string.Join(" ", warnings), "Всё равно одобрить", () => StoreAsync(rows));
        return Task.CompletedTask;
    }

    private async Task StoreAsync(IReadOnlyList<SubmissionRow> rows)
    {
        var done = 0;
        Result = "";
        await RunAsync(async () =>
        {
            try
            {
                foreach (var row in rows)
                {
                    var (topic, question) = (row.Topic, row.Source.Question);
                    // The folder comes first: if the bank refuses, it is one more that nobody uses, on the screen «Медиа».
                    var files = !row.Files.AreNew || botMedia.Store == null ? [] : new[] { (File: question.File, row.Files.QuestionProblem), (File: question.AnswerFile, row.Files.AnswerProblem) }
                        .Where(f => f.File != null && f.Item2.Length == 0).Select(f => (f.File!.MultimediaId, f.File.For, f.File.Name)).ToList();
                    var id = files.Count == 0 ? MultimediaIds.Empty : await media.CopyFromAsync(botMedia.Store!, row.Type.Value, files);
                    var approval = new Approval(topic.Topic, question, topic.Target.Value, topic.NewName, topic.Author.Value, topic.NewAuthorName,
                        row.Type.Value, row.Level.Value, row.Text, row.Answer, MultimediaIds.IsEmpty(id) ? null : id);
                    await Task.Run(() => submissions.ApproveAsync(approval));
                    done++;
                }
            }
            finally
            {
                if (done > 0) await LoadAsync();
            }
        });
        var left = _all.FirstOrDefault(t => t.Topic.Id == rows[0].Topic.Topic.Id)?.Rows.Count(r => r.IsWaiting) ?? 0;
        Result = $"Одобрено: {done}{(left > 0 ? $", ждут ещё: {left}" : "")}";
    }

    private bool CanReject() => !IsBusy && Selected is { IsWaiting: true };

    [RelayCommand(CanExecute = nameof(CanReject))]
    private Task RejectAsync()
    {
        var row = Selected!;
        Result = "";
        return RunAsync(async () =>
        {
            await submissions.RejectAsync(row.Topic.Topic, row.Source.Question, row.Note);
            await LoadAsync();
        });
    }

    private bool CanReopen() => !IsBusy && Selected is { } row && (row.Status == SubmissionStatus.Rejected || row is { Status: SubmissionStatus.Approved, InBank: null });

    /// <summary>Back to those that wait.</summary>
    [RelayCommand(CanExecute = nameof(CanReopen))]
    private Task ReopenAsync()
    {
        var row = Selected!;
        return RunAsync(async () =>
        {
            await submissions.ReopenAsync(row.Source.Question.Id);
            await LoadAsync();
        });
    }

    private bool CanShowInQuestions() => !IsBusy && Selected?.InBank != null;

    [RelayCommand(CanExecute = nameof(CanShowInQuestions))]
    private Task ShowInQuestionsAsync() => navigator.OpenAsync(Screen.Questions, new QuestionFilter(Topic: bank.Topics.First(t => t.Id == Selected!.InBank!.TopicId).Name));
}
