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

public enum SubmissionFilter { Waiting, Returned, Accepted, All }

/// <summary>Topics people sent to the Telegram bot: one is taken, its questions are marked, and it goes to the bank or back to its author as a whole.</summary>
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
        [new(SubmissionFilter.Waiting, "К ревизии"), new(SubmissionFilter.Returned, "К доработке"), new(SubmissionFilter.Accepted, "Принятые"), new(SubmissionFilter.All, "Все темы")];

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

    /// <summary>What was done last.</summary>
    [ObservableProperty]
    private string _result = "";

    public ConfirmationViewModel Confirmation { get; } = new();

    public Task Loading { get; private set; } = Task.CompletedTask;

    public bool IsConfigured => submissions.IsConfigured;

    public string Hint => IsConfigured ? "" : "Этот компьютер не знает, где бот. Впишите в .env строку ConnectionStrings__SibotDbContext (PostgreSQL бота, "
        + "отдельная роль, права для неё в README бота), а для картинок и видео SibotMedia__Provider, SibotMedia__RootPath (папка для копий) и SibotMedia__S3__ServiceUrl, Bucket, AccessKey, "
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
        var (oldTopics, oldRows) = (_all.ToDictionary(t => t.Topic.Id), _all.SelectMany(t => t.Rows).ToDictionary(r => r.Question.Id));
        _all = topics.Select(source =>
        {
            var topic = new SubmissionTopic(source, bank.Topics, bank.Authors);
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

    private void Filter()
    {
        Topics = _all.Where(t => Show.Value switch
        {
            SubmissionFilter.Waiting => t.IsWaiting,
            SubmissionFilter.Returned => t.Topic.State == TopicState.Returned,
            SubmissionFilter.Accepted => t.Topic.State == TopicState.Accepted,
            _ => true,
        }).ToList();
        Status = $"К ревизии: {_all.Count(t => t.IsWaiting)}";
        Selected = Selected == null ? null : Topics.SelectMany(t => t.Rows).FirstOrDefault(r => r.Question.Id == Selected.Question.Id);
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

    private void OnEdited(object? sender, PropertyChangedEventArgs? e)
    {
        if (e?.PropertyName is nameof(SubmissionRow.IsSelected) or nameof(SubmissionTopic.IsExpanded) or nameof(SubmissionTopic.WhyNotAccepted) or nameof(SubmissionTopic.Subtitle)) return;
        if (sender != null) Confirmation.Cancel(); // it was about what was there before
        if (sender is SubmissionRow row) row.Topic.OnRowChanged();
        OnBusyChanged();
    }

    protected override void OnBusyChanged()
    {
        foreach (var command in new IRelayCommand[] { TakeCommand, PostponeCommand, ReturnCommand, AcceptCommand, GoodCommand, FixCommand, RejectCommand }) command.NotifyCanExecuteChanged();
    }

    private bool IsOurs => !IsBusy && Current is { IsInReview: true };

    // ---- the topic ----

    private bool CanTake() => !IsBusy && Current is { CanTake: true };

    /// <summary>From now on its author cannot change it. Also one that was given back and is wanted again.</summary>
    [RelayCommand(CanExecute = nameof(CanTake))]
    private Task TakeAsync() => MoveAsync(TopicState.InReview, null, "Тема у вас на ревизии");

    private bool CanPostpone() => IsOurs;

    /// <summary>Back to those that wait; the marks stay.</summary>
    [RelayCommand(CanExecute = nameof(CanPostpone))]
    private Task PostponeAsync() => MoveAsync(TopicState.Submitted, null, "Тема снова ждёт, отметки сохранены");

    private bool CanReturn() => IsOurs && (Current!.Note.Trim().Length > 0 || Current.Rows.Any(r => r.Question.Mark is QuestionMark.Fix or QuestionMark.Rejected));

    /// <summary>To its author with the remarks.</summary>
    [RelayCommand(CanExecute = nameof(CanReturn))]
    private Task ReturnAsync()
    {
        var topic = Current!;
        Task Return() => MoveAsync(TopicState.Returned, topic.Note, "Отправлено автору");
        if (topic.Rows.Count(r => r.HasEdits) is not (> 0 and var lost)) return Return();
        Confirmation.Ask($"Вопросов с правкой или комментарием, но без отметки: {lost}. Это не сохранится.", "Всё равно отправить", Return);
        return Task.CompletedTask;
    }

    private bool CanAccept() => IsOurs && Current!.WhyNotAccepted.Length == 0;

    /// <summary>To the bank, except what was rejected. A question without a mark counts as good.</summary>
    [RelayCommand(CanExecute = nameof(CanAccept))]
    private Task AcceptAsync()
    {
        var topic = Current!;
        var warnings = new List<string>();
        if (topic is { Target.Value: { } topicId, Author.Value: { } authorId } && bank.OpenGamesSpoiledBy(authorId, topicId) is { Count: > 0 } games)
            warnings.Add($"{topic.Author.Name} играет в {string.Join(", ", games.Select(g => $"«{g.Name}»"))}, а тема стоит там на доске: с вопросом игрока её придётся заменить.");
        if (topic.Wanted.Where(r => r.Files.AnswerProblem.Length > 0).Select(r => r.Price).ToList() is { Count: > 0 } lacking)
            warnings.Add($"Ответы будут без файла ({string.Join(", ", lacking)}): {topic.Wanted.First(r => r.Files.AnswerProblem.Length > 0).Files.AnswerProblem}.");
        if (topic.Rows.Where(r => NoteOf(r) != null).Select(r => r.Price).ToList() is { Count: > 0 } unsaid)
            warnings.Add($"Комментарий без отметки ({string.Join(", ", unsaid)}): автор его не увидит.");
        if (warnings.Count == 0) return StoreAsync(topic);
        Confirmation.Ask(string.Join(" ", warnings), "Всё равно принять", () => StoreAsync(topic));
        return Task.CompletedTask;
    }

    private async Task StoreAsync(SubmissionTopic topic)
    {
        BankImportResult? stored = null;
        Files = []; // one that is played could not be fetched anew
        var isMoved = await MoveAsync(TopicState.Accepted, topic.Note, "", async () =>
        {
            // The folders come first: if the bank refuses, they are some more that nobody uses, on the screen «Медиа».
            var questions = new List<BankImportQuestion>();
            foreach (var row in topic.Wanted.ToList())
                questions.Add(new BankImportQuestion(row.Type.Value, row.Level.Value, row.Text.Trim(), row.Answer.Trim(), await CopyMediaAsync(row)));
            // What the topic has already is not added again: that is also how a move the bot did not take is repeated.
            stored = await Task.Run(() => bankService.ImportAsync(new BankImport(topic.IsNewAuthor ? topic.NewAuthorName : topic.Author.Name, topic.Topic.Lang,
                [new BankImportTopic(topic.Target.Value, topic.IsNewTopic ? topic.NewName : topic.Target.Name, TopicDifficulty.Round, questions, topic.Topic.Rounds)])));
        });
        if (Selected != null && Files.Count == 0) Loading = ShowFilesAsync(Selected);
        if (!isMoved && stored != null) Errors.ShowError($"{Errors.Text} Вопросы уже в банке: примите тему ещё раз, вторых копий не будет");
        if (!isMoved || stored == null) return;
        var known = topic.Wanted.Count() - stored.Added;
        Result = $"Принято вопросов: {topic.Wanted.Count()}{(known > 0 ? $", уже были в банке: {known}" : "")}";
    }

    /// <summary>The Id of its files in the store of the game; null: none.</summary>
    private async Task<string?> CopyMediaAsync(SubmissionRow row)
    {
        var files = new[] { (row.Question.File, row.Files.QuestionProblem), (File: row.Question.AnswerFile, row.Files.AnswerProblem) }
            .Where(f => f.File != null && f.Item2.Length == 0).Select(f => (f.File!.MultimediaId, f.File.For, f.File.Name)).ToList();
        if (files.Count == 0 || botMedia.Store == null) return null;
        var id = await media.CopyFromAsync(botMedia.Store, row.Type.Value, files);
        return MultimediaIds.IsEmpty(id) ? null : id;
    }

    /// <summary>The topic moves and everything is read again, also when it was not any more where it was.</summary>
    private async Task<bool> MoveAsync(TopicState to, string? note, string result, Func<Task>? together = null)
    {
        var topic = Current!.WithMarks;
        Result = "";
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        return await RunAsync(async () =>
        {
            await ReloadingAsync(() => Task.Run(() => submissions.MoveAsync(topic, to, note, together)));
            // It is not among those any more: the screen follows it.
            if (to == TopicState.InReview && Show.Value == SubmissionFilter.Returned) SetProperty(ref _show, Filters[0], nameof(Show));
            await LoadAsync();
            Result = result;
        });
    }

    private async Task ReloadingAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (BankRuleException)
        {
            await LoadAsync();
            throw;
        }
    }

    // ---- its questions ----

    private bool CanMark() => IsOurs;

    private bool CanMarkGood() => IsOurs && Selected!.Problems.Length == 0;

    private bool CanMarkFix() => IsOurs && !string.IsNullOrWhiteSpace(Selected!.Note);

    /// <summary>With what was corrected in the fields. Its author cannot change it any more.</summary>
    [RelayCommand(CanExecute = nameof(CanMarkGood))]
    private Task GoodAsync() => MarkAsync(QuestionMark.Good, NoteOf(Selected!), Selected!.Correction);

    [RelayCommand(CanExecute = nameof(CanMarkFix))]
    private Task FixAsync() => MarkAsync(QuestionMark.Fix, Selected!.Note.Trim(), null);

    [RelayCommand(CanExecute = nameof(CanMark))]
    private Task RejectAsync() => MarkAsync(QuestionMark.Rejected, NoteOf(Selected!), null);

    private static string? NoteOf(SubmissionRow row) => string.IsNullOrWhiteSpace(row.Note) ? null : row.Note.Trim();

    private async Task MarkAsync(QuestionMark mark, string? note, Correction? correction)
    {
        var row = Selected!;
        Result = "";
        if (!await RunAsync(() => ReloadingAsync(() => Task.Run(() => submissions.MarkAsync(row.Topic.Topic, row.Question.Id, mark, note, correction))))) return;
        row.Marked(mark, note, correction);
        // On to the next one that was not looked at, or was corrected.
        var rows = row.Topic.Rows.ToList();
        var at = rows.IndexOf(row);
        if (rows.Skip(at + 1).Concat(rows.Take(at)).FirstOrDefault(r => r.Question.Mark is QuestionMark.None or QuestionMark.Fixed) is { } next) Selected = next;
    }

    private DateTime _closeAsked;

    /// <summary>False the first time while corrections would be lost: the user is told and can close again, soon after.</summary>
    public bool MayClose()
    {
        var count = _all.SelectMany(t => t.Rows).Count(r => r.HasEdits) + _all.Count(t => t.IsInReview && t.Note.Trim().Length > 0);
        if (count == 0 || DateTime.UtcNow - _closeAsked < TimeSpan.FromSeconds(30)) return true;
        _closeAsked = DateTime.UtcNow;
        Errors.Show($"На проверке не сохранено правок и комментариев: {count}. Закройте ещё раз, чтобы выйти без них");
        return false;
    }
}
