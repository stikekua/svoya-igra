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

/// <summary>The media of the Telegram bot. Only read.</summary>
/// <param name="Problem">Why there is no store.</param>
public sealed record BotMedia(IMultimediaStore? Store, string Problem = "");

public enum SubmissionFilter { Waiting, Returned, Approved, Rejected, All }

/// <summary>Questions people sent to the Telegram bot: they are looked at and go to the bank, back to their author, or nowhere.</summary>
public partial class SubmissionsViewModel(ISubmissionService submissions, BotMedia botMedia, QuestionMedia media, BankState bank, IQuestionBankService bankService, ErrorStripViewModel errors)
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
        [new(SubmissionFilter.Waiting, "Ждут проверки"), new(SubmissionFilter.Returned, "На доработке"), new(SubmissionFilter.Approved, "Одобренные"), new(SubmissionFilter.Rejected, "Отклонённые"), new(SubmissionFilter.All, "Все")];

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

    /// <summary>What the last decision did.</summary>
    [ObservableProperty]
    private string _result = "";

    public ConfirmationViewModel Confirmation { get; } = new();

    public Task Loading { get; private set; } = Task.CompletedTask;

    public bool IsConfigured => submissions.IsConfigured;

    public string Hint => IsConfigured ? "" : "Этот компьютер не знает, где бот. Впишите в .env строку ConnectionStrings__SibotDbContext (PostgreSQL бота, "
        + "роль, которой можно писать только решения), а для картинок и видео SibotMedia__Provider, SibotMedia__RootPath (папка для копий) и SibotMedia__S3__ServiceUrl, Bucket, AccessKey, "
        + "SecretKey, потом запустите программу снова.";

    public override Task OpenAsync() => RunAsync(LoadAsync);

    private async Task LoadAsync()
    {
        if (!IsConfigured) return;
        Confirmation.Cancel();
        await bank.LoadAsync();
        var topics = await Task.Run(submissions.ReadAsync);
        var (folders, mediaProblem) = await ListMediaAsync(topics);
        var similar = await Task.Run(() => FindSimilar(topics, bank.Topics));
        var inBank = bank.Topics.Where(t => t.Difficulty == TopicDifficulty.Round).SelectMany(t => t.Questions).ToLookup(q => QuestionKey.Of(q.Text, q.Answer), q => q.TopicId);

        var (oldTopics, oldRows) = (_all.ToDictionary(t => t.Topic.Id), _all.SelectMany(t => t.Rows).ToDictionary(r => r.Question.Id));
        _all = topics.Select(source =>
        {
            var sentTo = source.Questions.Where(q => q.Status == SubmissionStatus.Approved).SelectMany(q => inBank[QuestionKey.Of(q.Text ?? "", q.Answer)])
                .GroupBy(id => id).OrderByDescending(g => g.Count()).Select(g => (int?)g.Key).FirstOrDefault();
            var topic = new SubmissionTopic(source, sentTo, bank.Topics, bank.Authors);
            if (oldTopics.TryGetValue(topic.Topic.Id, out var oldTopic)) topic.TakeFrom(oldTopic);
            topic.Rows = source.Questions.Select(q =>
            {
                var row = new SubmissionRow(topic, q, FilesOf(q, folders, mediaProblem), similar.GetValueOrDefault(q.Id, []));
                if (oldRows.TryGetValue(q.Id, out var oldRow)) row.TakeFrom(oldRow);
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
    private async Task<(IReadOnlyDictionary<string, StoredFolder> Folders, string Problem)> ListMediaAsync(IReadOnlyList<BotTopic> topics)
    {
        var none = new Dictionary<string, StoredFolder>();
        if (botMedia.Store is not { } store) return (none, botMedia.Problem);
        if (!topics.SelectMany(t => t.Questions).SelectMany(FilesOf).Any()) return (none, "");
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
        // An approved one is in the bank and found there. The Ids of the others are negative.
        var sent = topics.SelectMany(t => t.Questions.Where(q => q.Status != SubmissionStatus.Approved).Select(q => (Topic: t, Question: q))).ToList();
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

    private void Filter()
    {
        var order = Topics.SelectMany(t => t.Shown).Select(r => r.Question.Id).ToList();
        foreach (var topic in _all)
            topic.Shown = topic.Rows.Where(r => Show.Value switch
            {
                SubmissionFilter.Waiting => r.Question.IsWaiting,
                SubmissionFilter.Returned => r.Question.Status == SubmissionStatus.Returned,
                SubmissionFilter.Approved => r.Question.Status == SubmissionStatus.Approved,
                SubmissionFilter.Rejected => r.Question.Status == SubmissionStatus.Rejected,
                _ => true,
            }).ToList();
        Topics = _all.Where(t => t.Shown.Count > 0).ToList();
        Status = $"Ждут проверки: {_all.SelectMany(t => t.Rows).Count(r => r.Question.IsWaiting)}";
        // The same question, or the one that came after it: the user goes through them one by one.
        var rows = Topics.SelectMany(t => t.Shown).ToDictionary(r => r.Question.Id);
        var at = Selected == null ? -1 : order.IndexOf(Selected.Question.Id);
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
                foreach (var file in FilesOf(row.Question).Where(f => f.MultimediaId.Length > 0))
                {
                    if (await store.FetchAsync(file.MultimediaId, file.For, file.Name) is { } path)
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

    private static bool CanApprove(SubmissionRow row) => row.Question.IsWaiting && row.Problems.Length == 0 && row.Topic.Problem.Length == 0;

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
        ReturnCommand.NotifyCanExecuteChanged();
        RejectCommand.NotifyCanExecuteChanged();
        ReopenCommand.NotifyCanExecuteChanged();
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
        if (topic is { Target.Value: { } topicId, Author.Value: { } authorId } && bank.OpenGamesSpoiledBy(authorId, topicId) is { Count: > 0 } games)
            warnings.Add($"{topic.Author.Name} играет в {string.Join(", ", games.Select(g => $"«{g.Name}»"))}, а тема стоит там на доске: с вопросом игрока её придётся заменить.");
        if (rows.FirstOrDefault(r => r.Files.AnswerProblem.Length > 0) is { } lacking) warnings.Add($"Ответ будет без файла: {lacking.Files.AnswerProblem}.");
        if (warnings.Count == 0) return StoreAsync(rows);
        Confirmation.Ask(string.Join(" ", warnings), "Всё равно одобрить", () => StoreAsync(rows));
        return Task.CompletedTask;
    }

    private async Task StoreAsync(IReadOnlyList<SubmissionRow> rows)
    {
        var (done, known) = (0, 0);
        var isStale = false;
        Result = "";
        Files = []; // one that is played could not be fetched anew
        await RunAsync(async () =>
        {
            var row = rows[0];
            try
            {
                foreach (var next in rows)
                {
                    row = next;
                    var (topic, question) = (row.Topic, row.Question);
                    await submissions.DecideAsync(topic.Topic, question, SubmissionStatus.Approved, null, async () =>
                    {
                        // The folder comes first: if the bank refuses, it is one more that nobody uses, on the screen «Медиа».
                        var files = botMedia.Store == null ? [] : new[] { (File: question.File, row.Files.QuestionProblem), (File: question.AnswerFile, row.Files.AnswerProblem) }
                            .Where(f => f.File != null && f.Item2.Length == 0).Select(f => (f.File!.MultimediaId, f.File.For, f.File.Name)).ToList();
                        var id = files.Count == 0 ? MultimediaIds.Empty : await media.CopyFromAsync(botMedia.Store!, row.Type.Value, files);
                        // One the topic has already is not added again: that is also how a decision the bot did not take is repeated.
                        known += (await Task.Run(() => bankService.ImportAsync(new BankImport(topic.Author.Value == null ? topic.NewAuthorName : topic.Author.Name, topic.Topic.Lang,
                        [
                            new BankImportTopic(topic.Target.Value, topic.IsNewTopic ? topic.NewName : topic.Target.Name, TopicDifficulty.Round,
                                [new BankImportQuestion(row.Type.Value, row.Level.Value, row.Text.Trim(), row.Answer.Trim(), MultimediaIds.IsEmpty(id) ? null : id)], topic.Topic.Rounds),
                        ])))).Added == 0 ? 1 : 0;
                    });
                    done++;
                }
            }
            catch (Exception e)
            {
                isStale = e is BankRuleException; // its author has changed it: show that
                if (rows.Count == 1) throw;
                throw new InvalidOperationException($"{row.Price}, {row.Answer}: {e.GetBaseException().Message}");
            }
            finally
            {
                if (done > 0 || isStale) await LoadAsync();
            }
        });
        if (Selected != null && Files.Count == 0) Loading = ShowFilesAsync(Selected);
        var left = _all.FirstOrDefault(t => t.Topic.Id == rows[0].Topic.Topic.Id)?.Rows.Count(r => r.Question.IsWaiting) ?? 0;
        Result = $"Одобрено: {done}{(known > 0 ? $", уже были в банке: {known}" : "")}{(left > 0 ? $", ждут ещё: {left}" : "")}";
    }

    private DateTime _closeAsked;

    /// <summary>False the first time while corrections would be lost: the user is told and can close again, soon after.</summary>
    public bool MayClose()
    {
        var count = _all.SelectMany(t => t.Rows).Count(r => r.HasEdits);
        if (count == 0 || DateTime.UtcNow - _closeAsked < TimeSpan.FromSeconds(30)) return true;
        _closeAsked = DateTime.UtcNow;
        Errors.Show($"На проверке исправлено и не одобрено вопросов: {count}. Закройте ещё раз, чтобы выйти без этих правок");
        return false;
    }

    private bool CanReject() => !IsBusy && Selected is { Question.IsWaiting: true };

    private bool CanReturn() => CanReject() && !string.IsNullOrWhiteSpace(Selected!.Note);

    /// <summary>To its author, who corrects it in the bot; then it waits here again.</summary>
    [RelayCommand(CanExecute = nameof(CanReturn))]
    private Task ReturnAsync() => DecideAsync(SubmissionStatus.Returned, Selected!.Note, "Отправлено автору");

    [RelayCommand(CanExecute = nameof(CanReject))]
    private Task RejectAsync() => DecideAsync(SubmissionStatus.Rejected, Selected!.Note, "Отклонено");

    private bool CanReopen() => !IsBusy && Selected is { Question.Status: SubmissionStatus.Rejected or SubmissionStatus.Returned };

    /// <summary>Back to those that wait.</summary>
    [RelayCommand(CanExecute = nameof(CanReopen))]
    private Task ReopenAsync() => DecideAsync(SubmissionStatus.New, null, "Снова ждёт проверки");

    private async Task DecideAsync(SubmissionStatus status, string? note, string result)
    {
        var (topic, question) = (Selected!.Topic.Topic, Selected.Question);
        Result = "";
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (await RunAsync(async () =>
            {
                try
                {
                    await Task.Run(() => submissions.DecideAsync(topic, question, status, note));
                }
                catch (BankRuleException)
                {
                    await LoadAsync(); // its author has changed it
                    throw;
                }
                await LoadAsync();
            })) Result = result;
    }
}
