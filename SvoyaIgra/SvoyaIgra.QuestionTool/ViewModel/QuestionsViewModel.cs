using CommunityToolkit.Mvvm.ComponentModel;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.QuestionTool.ViewModel;

/// <param name="Value">What is let through; null: everything.</param>
public sealed record FilterOption<T>(T? Value, string Name);

public partial class QuestionsViewModel : ScreenViewModel
{
    private static readonly FilterOption<int?> AllAuthors = new(null, "Все авторы");

    private readonly BankState _bank;
    private readonly HashSet<int> _expanded = []; // topics the user opened; a search opens others only for itself
    private bool _isApplying;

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
    private IReadOnlyList<FilterOption<int?>> _authors = [AllAuthors];

    [ObservableProperty]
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

    public QuestionsViewModel(BankState bank, QuestionCardViewModel card, ErrorStripViewModel errors) : base(errors)
    {
        _bank = bank;
        Card = card;
        (_kind, _author, _lang) = (Kinds[0], AllAuthors, Languages[0]);
        bank.MediaChecked += OnMediaChecked;
        bank.QuestionChanged += OnQuestionChanged;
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
        (OnlyWithoutMedia, OnlyIncomplete) = (filter.WithoutMedia, filter.Incomplete);
        _isApplying = false;
        Refresh();
    }

    partial void OnSearchChanged(string value) => Refresh();
    partial void OnKindChanged(FilterOption<TopicDifficulty?>? value) => Refresh();
    partial void OnAuthorChanged(FilterOption<int?>? value) => Refresh();
    partial void OnLangChanged(FilterOption<string>? value) => Refresh();
    partial void OnOnlyWithoutMediaChanged(bool value) => Refresh();
    partial void OnOnlyIncompleteChanged(bool value) => Refresh();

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

    private bool LacksMedia(BankQuestionDto question) => _bank.WithoutMedia?.Contains(question.Id) == true;

    private void Refresh()
    {
        if (_isApplying) return;
        var search = Search.Trim();
        bool Found(string text) => text.Contains(search, StringComparison.CurrentCultureIgnoreCase);

        var nodes = new List<TopicNode>();
        foreach (var topic in _bank.Topics)
        {
            if (Kind?.Value is { } kind && topic.Difficulty != kind) continue;
            if (Lang?.Value is { } lang && topic.Lang != lang) continue;
            if (OnlyIncomplete && !BankCounts.IsIncomplete(topic)) continue;

            var questions = topic.Questions.Where(q => (Author?.Value is not { } author || q.AuthorId == author) && (!OnlyWithoutMedia || LacksMedia(q))).ToList();
            var isFoundByName = search.Length == 0 || Found(topic.Name);
            if (!isFoundByName) questions = questions.Where(q => Found(q.Text) || Found(q.Answer)).ToList();
            var isNarrowed = !isFoundByName || Author?.Value != null || OnlyWithoutMedia;
            if (isNarrowed && questions.Count == 0) continue;

            var node = new TopicNode(topic, questions.Select(q => new QuestionNode(q, topic.Name) { LacksMedia = LacksMedia(q) }).ToList())
            {
                IsExpanded = search.Length > 0 || OnlyWithoutMedia || _expanded.Contains(topic.Id),
            };
            node.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(TopicNode.IsExpanded)) return;
                if (node.IsExpanded) _expanded.Add(node.Id);
                else _expanded.Remove(node.Id);
            };
            nodes.Add(node);
        }

        var selected = Selected?.Question.Id;
        Topics = nodes;
        Selected = nodes.SelectMany(t => t.Questions).FirstOrDefault(q => q.Question.Id == selected);
        Status = $"Тем: {nodes.Count} · вопросов: {nodes.Sum(t => t.Questions.Count)}"
            + (OnlyWithoutMedia && _bank.WithoutMedia == null ? _bank.MediaCheckFailed ? " · медиа не проверены" : " · медиа проверяются…" : "");
    }
}
