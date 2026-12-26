using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SvoyaIgra.Dal.Dto;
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

    public QuestionsViewModel(BankState bank, QuestionCardViewModel card, SetExporter exporter, IToolDialogs dialogs, ErrorStripViewModel errors) : base(errors)
    {
        (_exporter, _dialogs) = (exporter, dialogs);
        _bank = bank;
        Card = card;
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
        if (newValue != null) newValue.IsSelected = true;
        // A search makes new rows; the card of the same question stays as it is.
        if (newValue?.Question.Id != Card.Question?.Id) _ = Card.ShowAsync(newValue?.Question);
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
        if (oldId < 0 && now != null) _expanded.Add(now.TopicId); // the row of a new topic was another one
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
    }

    /// <summary>
    /// The rows are made again. The selected one stays whatever the filters say now: the user may be writing in it, and this
    /// comes without a click of theirs.
    /// </summary>
    private void OnDraftProposed()
    {
        _closeAsked = default;
        OnPropertyChanged(nameof(DraftCount));
        Refresh(keepsSelected: true);
    }

    public int DraftCount => Card.Edit.DraftCount;

    /// <summary>False the first time while something is not saved: the user is told and can close again, soon after.</summary>
    public bool MayClose()
    {
        if (DraftCount == 0 || DateTime.UtcNow - _closeAsked < TimeSpan.FromSeconds(30)) return true;
        _closeAsked = DateTime.UtcNow;
        Errors.Show($"Не сохранено вопросов: {DraftCount}, в списке они с карандашом. Закройте ещё раз, чтобы выйти без них");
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
        foreach (var topic in Card.Edit.NewTopics.Concat(_bank.Topics))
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
        Status = $"Тем: {nodes.Count} · вопросов: {nodes.Sum(t => t.Questions.Count)}"
            + (OnlyWithoutMedia && _bank.WithoutMedia == null ? _bank.MediaCheckFailed ? " · медиа не проверены" : " · медиа проверяются…" : "");
    }
}
