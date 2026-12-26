using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.QuestionTool.ViewModel;

/// <param name="PersonId">Who must not have heard it; null: nobody, if <paramref name="OnlyFresh"/>.</param>
public sealed record HeardOption(string Name, bool OnlyFresh = false, int? PersonId = null);

/// <param name="Value">What is let through; null: everything.</param>
public sealed record FilterOption<T>(T? Value, string Name);

public partial class QuestionsViewModel : ScreenViewModel
{
    private static readonly FilterOption<int?> AllAuthors = new(null, "Все авторы");

    private static readonly HeardOption Everybody = new("Кто слышал: неважно"), Fresh = new("Ещё не сыграны", OnlyFresh: true);

    private readonly BankState _bank;
    private readonly SetExporter _exporter;
    private readonly IToolDialogs _dialogs;
    private readonly HashSet<int> _expanded = []; // topics the user opened; a search opens others only for itself
    private bool _isApplying;
    private readonly HashSet<int> _settled = []; // topics that were new and have gone to their place by name
    private readonly Dictionary<int, string> _placeOf = []; // the names by which topics renamed here stand in the tree until the screen is opened again
    private int? _pinned; // saved just now: stays in sight although a filter would hide it
    private DateTime _closeAsked;

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    private FilterOption<TopicDifficulty?>? _kind;

    [ObservableProperty]
    private FilterOption<int?>? _author;

    [ObservableProperty]
    private FilterOption<string>? _lang;

    [ObservableProperty]
    private bool _onlyWithoutMedia;

    [ObservableProperty]
    private bool _onlyIncomplete;

    [ObservableProperty]
    private bool _onlySimilar;

    [ObservableProperty]
    private bool _onlyPatched;

    /// <summary>Drafts of agents that wait for the user.</summary>
    [ObservableProperty]
    private bool _onlyFromAgent;

    [ObservableProperty]
    private IReadOnlyList<HeardOption> _heardBy = [Everybody, Fresh];

    [ObservableProperty]
    private HeardOption? _heard = Everybody;

    [ObservableProperty]
    private IReadOnlyList<FilterOption<int?>> _authors = [AllAuthors];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    private IReadOnlyList<TopicNode> _topics = [];

    [ObservableProperty]
    private QuestionNode? _selected;

    /// <summary>How much the filters leave.</summary>
    [ObservableProperty]
    private string _status = "";

    public IReadOnlyList<FilterOption<TopicDifficulty?>> Kinds { get; } =
        [new(null, "Раунд и финал"), new(TopicDifficulty.Round, "Раунд"), new(TopicDifficulty.Final, "Финал")];

    public IReadOnlyList<FilterOption<string>> Languages { get; } =
        [new(null, "Все языки"), .. Language.SupportedLangs.Select(l => new FilterOption<string>(l, l))];

    /// <summary>The selected question.</summary>
    public QuestionCardViewModel Card { get; }

    /// <summary>The selected topic: one of the two is shown.</summary>
    public TopicEditViewModel Topic { get; }

    public QuestionsViewModel(BankState bank, ITopicService topics, QuestionCardViewModel card, SetExporter exporter, IToolDialogs dialogs, ErrorStripViewModel errors) : base(errors)
    {
        (_exporter, _dialogs) = (exporter, dialogs);
        _bank = bank;
        Card = card;
        Topic = new TopicEditViewModel(bank, topics, errors, new TopicHost(NextAsync, ReloadAsync, card.Edit.ChangeNewTopic));
        Topic.UnsavedChanged += id =>
        {
            _closeAsked = default;
            if (Topics.FirstOrDefault(t => t.Id == id) is { } node) node.HasDraft = Topic.IsUnsaved(id);
        };
        (_kind, _author, _lang) = (Kinds[0], AllAuthors, Languages[0]);
        bank.MediaChecked += OnMediaChecked;
        bank.QuestionChanged += OnQuestionChanged;
        bank.QuestionStored += OnQuestionStored;
        bank.SimilarFound += () =>
        {
            if (OnlySimilar) Refresh();
        };
        card.Edit.DraftChanged += OnDraftChanged;
        card.Edit.DraftProposed += OnDraftProposed;
        card.OpenRequested += Show;
        card.NewRequested += Begin;
    }

    public override Task OpenAsync() => RunAsync(async () =>
    {
        await _bank.LoadAsync();
        _placeOf.Clear();
        var unfinished = Card.Edit.NewQuestions.Select(q => q.TopicId).ToHashSet();
        _settled.UnionWith(_bank.Topics.Select(t => t.Id).Where(id => Card.Edit.WasNew(id) && !unfinished.Contains(id)));
        var author = Author ?? AllAuthors;
        List<FilterOption<int?>> authors = [AllAuthors, .. _bank.Questions.DistinctBy(q => q.AuthorId)
            .OrderBy(q => q.AuthorName, StringComparer.CurrentCultureIgnoreCase).Select(q => new FilterOption<int?>(q.AuthorId, q.AuthorName))];
        // An author without questions stays the filter: everybody's questions would be a wrong answer.
        if (authors.All(a => a.Value != author.Value)) authors.Add(author);
        _isApplying = true;
        Authors = authors;
        Author = authors.First(a => a.Value == author.Value);
        var heard = Heard ?? Everybody;
        HeardBy = [Everybody, Fresh, .. _bank.Games.Games.SelectMany(g => g.People).DistinctBy(p => p.Id)
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).Select(p => new HeardOption($"Не слышал: {p.Name}", PersonId: p.Id))];
        Heard = HeardBy.FirstOrDefault(h => h == heard, Everybody);
        _isApplying = false;
        Refresh();
        _ = Card.ShowAsync(Selected?.Question); // the files may have changed too
    });

    /// <summary>The filters another screen wants instead of those that are set.</summary>
    public void Apply(QuestionFilter filter)
    {
        _isApplying = true;
        Search = filter.Topic ?? "";
        (Kind, Lang) = (Kinds[0], Languages[0]);
        Author = filter.AuthorId is { } id
            ? Authors.FirstOrDefault(a => a.Value == id) ?? new FilterOption<int?>(id, filter.AuthorName ?? "") // the bank is read afterwards
            : AllAuthors;
        (OnlyWithoutMedia, OnlyIncomplete, OnlySimilar, OnlyPatched, OnlyFromAgent, Heard) = (filter.WithoutMedia, filter.Incomplete, filter.Similar, filter.Patched, filter.FromAgent, filter.Fresh ? Fresh : Everybody);
        _isApplying = false;
        OnFilterChanged();
    }

    partial void OnSearchChanged(string value) => OnFilterChanged();
    partial void OnKindChanged(FilterOption<TopicDifficulty?>? value) => OnFilterChanged();
    partial void OnAuthorChanged(FilterOption<int?>? value) => OnFilterChanged();
    partial void OnLangChanged(FilterOption<string>? value) => OnFilterChanged();
    partial void OnOnlyWithoutMediaChanged(bool value) => OnFilterChanged();
    partial void OnOnlyIncompleteChanged(bool value) => OnFilterChanged();
    partial void OnOnlySimilarChanged(bool value) => OnFilterChanged();
    partial void OnOnlyPatchedChanged(bool value) => OnFilterChanged();
    partial void OnOnlyFromAgentChanged(bool value) => OnFilterChanged();
    partial void OnHeardChanged(HeardOption? value) => OnFilterChanged();

    private void OnFilterChanged()
    {
        if (_isApplying) return;
        _pinned = null;
        Refresh();
    }

    partial void OnSelectedChanged(QuestionNode? oldValue, QuestionNode? newValue)
    {
        if (oldValue != null) oldValue.IsSelected = false;
        if (newValue != null)
        {
            newValue.IsSelected = true;
            Topic.Show(null);
            MarkTopic();
        }
        // A search makes new rows; the card of the same question stays as it is.
        if (newValue?.Question.Id != Card.Question?.Id) _ = Card.ShowAsync(newValue?.Question);
    }

    /// <summary>A click on a topic; what is written in the question before stays its draft.</summary>
    public void SelectTopic(int topicId)
    {
        Selected = null;
        Topic.Show(Card.Edit.FindTopic(topicId));
        MarkTopic();
    }

    /// <summary>Only the row of the topic that is shown is selected: one that is out of sight would select itself when it is scrolled to.</summary>
    private void MarkTopic()
    {
        foreach (var node in Topics) node.IsSelected = node.Id == Topic.Topic?.Id;
    }

    /// <summary>A topic was changed: the bank is read again. What the user has gone to meanwhile stays.</summary>
    private async Task ReloadAsync(int from, int? to)
    {
        var before = _bank.Topics.FirstOrDefault(t => t.Id == from);
        await _bank.LoadAsync();
        if (before != null && _bank.Topics.Any(t => t.Id == from && t.Name != before.Name)) _placeOf.TryAdd(before.Id, before.Name);
        if (to != from && Topic.Topic?.Id == from)
        {
            Topic.Show(to is { } id ? Card.Edit.FindTopic(id) : null);
            if (to is { } into) _expanded.Add(into); // the questions came there
        }
        Refresh();
    }

    /// <summary>By name as the bank has them, but those renamed here where they were.</summary>
    private List<BankTopicDto> InPlace(IEnumerable<BankTopicDto> topics)
    {
        var all = topics.ToList();
        var renamed = all.Where(t => _placeOf.ContainsKey(t.Id)).OrderBy(t => _placeOf[t.Id], StringComparer.CurrentCultureIgnoreCase).ToList();
        all.RemoveAll(renamed.Contains);
        foreach (var topic in renamed)
        {
            var next = all.FindIndex(t => string.Compare(_placeOf.GetValueOrDefault(t.Id, t.Name), _placeOf[topic.Id], StringComparison.CurrentCultureIgnoreCase) > 0);
            all.Insert(next < 0 ? all.Count : next, topic);
        }
        return all;
    }

    private void OnMediaChecked()
    {
        if (OnlyWithoutMedia) Refresh();
        else
            foreach (var node in Topics.SelectMany(t => t.Questions)) node.LacksMedia = LacksMedia(node.Question);
    }

    /// <summary>The row stays, also when the filter would not let it through any more: it must not vanish under the hand.</summary>
    private void OnQuestionChanged(BankQuestionDto question)
    {
        if (Topics.SelectMany(t => t.Questions).FirstOrDefault(q => q.Question.Id == question.Id) is not { } node) return;
        node.Question = question;
        node.LacksMedia = LacksMedia(question);
    }

    private void OnQuestionStored(int oldId, BankQuestionDto? now)
    {
        if (Selected?.Question.Id != oldId)
        {
            Refresh();
            return;
        }
        _pinned = now?.Id;
        if (now != null && (oldId < 0 || Card.Edit.WasNew(now.TopicId))) _expanded.Add(now.TopicId); // the row of a new topic was another one
        Refresh(now?.Id);
        _ = Card.ShowAsync(now);
    }

    private void OnDraftChanged(int questionId)
    {
        _closeAsked = default;
        OnPropertyChanged(nameof(DraftCount));
        var node = Topics.SelectMany(t => t.Questions).FirstOrDefault(q => q.Question.Id == questionId);
        if (node == null) return;
        (node.HasDraft, node.IsFromAgent) = (Card.Edit.HasDraft(questionId), Card.Edit.IsFromAgent(questionId));
        if (node is { IsNew: true, HasDraft: false }) Refresh(); // thrown away
        else if (Topics.Any(t => t.IsNew && Card.Edit.NewTopics.All(n => n.Id != t.Id))) Refresh(keepsSelected: true); // the last question of a new topic went back
    }

    /// <summary>
    /// The rows are made again. The selected one stays whatever the filters say now: the user may be writing in it, and this
    /// comes without a click of theirs.
    /// </summary>
    private void OnDraftProposed()
    {
        _closeAsked = default;
        OnPropertyChanged(nameof(DraftCount));
        // The user has just sent the question to another topic: it goes there in sight.
        if (Selected is { } selected && Card.Edit.Current is { } now && now.Id == selected.Question.Id && now.TopicId != selected.Question.TopicId) _expanded.Add(now.TopicId);
        Refresh(keepsSelected: true);
    }

    public int DraftCount => Card.Edit.DraftCount;

    /// <summary>False the first time while something is not saved: the user is told and can close again, soon after.</summary>
    public bool MayClose()
    {
        if (DraftCount + Topic.UnsavedCount == 0 || DateTime.UtcNow - _closeAsked < TimeSpan.FromSeconds(30)) return true;
        _closeAsked = DateTime.UtcNow;
        Errors.Show($"Не сохранено {string.Join(", ", new[] { (Name: "вопросов", Count: DraftCount), (Name: "тем", Count: Topic.UnsavedCount) }.Where(n => n.Count > 0).Select(n => $"{n.Name}: {n.Count}"))}, в списке они с карандашом. Закройте ещё раз, чтобы выйти без них");
        return false;
    }

    private bool CanExport() => !IsBusy && Topics.Any(t => t.Questions.Any(q => !q.IsNew));

    protected override void OnBusyChanged() => ExportCommand.NotifyCanExecuteChanged();

    /// <summary>What the filters leave, as a CSV set with its media.</summary>
    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportAsync()
    {
        if (_dialogs.SaveFile("Экспорт вопросов", "CSV|*.csv", $"вопросы {DateTime.Now:yyyy-MM-dd}.csv") is not { } path) return;
        var shown = Topics.SelectMany(t => t.Questions).Select(q => q.Question.Id).ToHashSet();
        var topics = _bank.Topics.Select(t => t with { Questions = t.Questions.Where(q => shown.Contains(q.Id)).ToList() }).Where(t => t.Questions.Count > 0).ToList();
        ExportResult? result = null;
        if (!await RunAsync(async () => result = await Task.Run(() => _exporter.WriteAsync(path, topics)))) return;

        var remarks = new List<string> { $"Выгружено вопросов: {result!.Questions}, файлов: {result.Files}" };
        if (result.WithoutFiles.Count > 0) remarks.Add($"без файлов в хранилище: {result.WithoutFiles.Count}");
        if (topics.Select(t => t.Lang).Distinct().Count() > 1) remarks.Add("вопросы на разных языках, а импорт читает файл как один язык");
        if (topics.SelectMany(t => t.Questions).Select(q => q.AuthorId).Distinct().Count() > 1) remarks.Add("вопросы разных авторов, в другой базе у них будет один");
        if (DraftCount > 0) remarks.Add("несохранённые правки в файл не попали");
        Errors.Show(string.Join("; ", remarks));
    }

    [RelayCommand]
    private void NewQuestion(TopicNode topic) => Begin(topic.Id);

    private void Begin(int topicId)
    {
        try
        {
            var question = Card.Edit.AddNew(topicId);
            _expanded.Add(topicId);
            Refresh(question.Id);
        }
        catch (BankRuleException e)
        {
            Errors.Show(e);
        }
    }

    /// <summary>A question of the bank, whatever the filters say.</summary>
    private void Show(int questionId)
    {
        if (Topics.All(t => t.Questions.All(q => q.Question.Id != questionId))) Apply(new QuestionFilter());
        Selected = Topics.SelectMany(t => t.Questions).FirstOrDefault(q => q.Question.Id == questionId);
        if (Topics.FirstOrDefault(t => Selected != null && t.Questions.Contains(Selected)) is { } topic) topic.IsExpanded = true;
    }

    private bool LacksMedia(BankQuestionDto question) => _bank.WithoutMedia?.Contains(question.Id) == true;

    /// <param name="select">The question to select; null: the one that is.</param>
    /// <param name="keepsSelected">The selected question is shown although a filter would hide it.</param>
    private void Refresh(int? select = null, bool keepsSelected = false)
    {
        if (_isApplying) return;
        var kept = keepsSelected ? Selected?.Question.Id : null;
        var created = Card.Edit.NewQuestions.ToLookup(q => q.TopicId);
        var search = Search.Trim();
        bool Found(string text) => text.Contains(search, StringComparison.CurrentCultureIgnoreCase);

        var nodes = new List<TopicNode>();
        // New topics come first. One whose first question was saved stays among them until the screen is opened again: the user goes on with the next one.
        var first = Card.Edit.NewTopics.Concat(_bank.Topics.Where(t => Card.Edit.WasNew(t.Id) && !_settled.Contains(t.Id)))
            .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (var topic in first.Concat(InPlace(_bank.Topics.Except(first))))
        {
            var keeps = kept != null && (topic.Questions.Any(q => q.Id == kept) || created[topic.Id].Any(q => q.Id == kept));
            if (!keeps && ((Kind?.Value is { } kind && topic.Difficulty != kind) || (Lang?.Value is { } lang && topic.Lang != lang)
                || (OnlyIncomplete && !BankCounts.IsIncomplete(topic)))) continue;

            var questions = topic.Questions.Where(q => (Author?.Value is not { } author || q.AuthorId == author) && (!OnlyWithoutMedia || LacksMedia(q))
                && (!OnlySimilar || _bank.Similar.ContainsKey(q.Id)) && (!OnlyPatched || _bank.Patched.Contains(q.Id)) && (!OnlyFromAgent || Card.Edit.IsFromAgent(q.Id))
                && (Heard?.OnlyFresh != true || !_bank.WasPlayed(q.Id)) && (Heard?.PersonId is not { } person || !_bank.WasHeardBy(q.Id, person))).ToList();
            var isFoundByName = search.Length == 0 || Found(topic.Name);
            if (!isFoundByName) questions = questions.Where(q => Found(q.Text) || Found(q.Answer)).ToList();
            questions.AddRange(topic.Questions.Where(q => (q.Id == _pinned || q.Id == kept) && !questions.Contains(q)).ToList());
            questions.AddRange(created[topic.Id].Where(q => !OnlyFromAgent || q.Id == kept || Card.Edit.IsFromAgent(q.Id)));
            var isNarrowed = !isFoundByName || Author?.Value != null || OnlyWithoutMedia || OnlySimilar || OnlyPatched || OnlyFromAgent || Heard is { OnlyFresh: true } or { PersonId: not null };
            if (isNarrowed && questions.Count == 0) continue;

            var node = new TopicNode(topic, questions.Select(q => new QuestionNode(q, topic.Name) { LacksMedia = LacksMedia(q), HasDraft = Card.Edit.HasDraft(q.Id), IsFromAgent = Card.Edit.IsFromAgent(q.Id) }).ToList())
            {
                IsExpanded = search.Length > 0 || OnlyWithoutMedia || OnlySimilar || OnlyPatched || OnlyFromAgent || _expanded.Contains(topic.Id),
            };
            node.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(TopicNode.IsExpanded)) return;
                if (node.IsExpanded) _expanded.Add(node.Id);
                else _expanded.Remove(node.Id);
            };
            nodes.Add(node);
        }

        // Another program deleted the topic: what was written for it must not go with it.
        foreach (var lost in created.Where(g => Card.Edit.FindTopic(g.Key) == null))
            nodes.Add(new TopicNode(new BankTopicDto(lost.Key, "Темы больше нет", "", TopicDifficulty.Round, []), lost.Select(q => new QuestionNode(q, "") { HasDraft = true }).ToList())
                { IsExpanded = true });

        var selected = select ?? Selected?.Question.Id;
        Topics = nodes;
        Selected = nodes.SelectMany(t => t.Questions).FirstOrDefault(q => q.Question.Id == selected);
        // The topic may be in the bank by now, or not there any more; a filter that hides its row does not close it.
        Topic.Follow(Card.Edit.FindTopic);
        MarkTopic();
        foreach (var node in nodes) node.HasDraft = Topic.IsUnsaved(node.Id);
        Status = $"Тем: {nodes.Count} · вопросов: {nodes.Sum(t => t.Questions.Count)}"
            + (OnlyWithoutMedia && _bank.WithoutMedia == null ? _bank.MediaCheckFailed ? " · медиа не проверены" : " · медиа проверяются…" : "");
    }
}
