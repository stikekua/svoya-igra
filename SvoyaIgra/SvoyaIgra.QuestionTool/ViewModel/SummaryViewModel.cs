using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.QuestionTool.ViewModel;

public enum SummaryTile { Topics, Questions, Authors, Incomplete, WithoutMedia, Similar, Patched }

public sealed record TypeCount(string Name, int Count);

/// <summary>The bank in numbers.</summary>
public partial class SummaryViewModel : ScreenViewModel
{
    private const string NoQuestions = "нет вопросов";

    private readonly BankState _bank;
    private readonly IAuthorService _authors;
    private readonly INavigator _navigator;

    [ObservableProperty] private int _topicCount;
    [ObservableProperty] private string _topicKinds = "";
    [ObservableProperty] private int _questionCount;
    [ObservableProperty] private string _questionLanguages = "";
    [ObservableProperty] private int _authorCount;
    [ObservableProperty] private string _authorAverage = "";
    [ObservableProperty] private int _incompleteCount;
    /// <summary>Dots while the media are checked.</summary>
    [ObservableProperty] private string _withoutMedia = "…";
    [ObservableProperty] private bool _hasWithoutMedia;
    [ObservableProperty] private int _similarCount;
    [ObservableProperty] private int _patchedCount;
    [ObservableProperty] private IReadOnlyList<TypeCount> _types = [];
    /// <summary>The longest bar.</summary>
    [ObservableProperty] private int _mostOfOneType = 1;

    public SummaryViewModel(BankState bank, IAuthorService authors, INavigator navigator, ErrorStripViewModel errors) : base(errors)
    {
        (_bank, _authors, _navigator) = (bank, authors, navigator);
        bank.MediaChecked += ShowMedia;
        bank.SimilarFound += () => SimilarCount = bank.Similar.Count;
    }

    public override Task OpenAsync() => RunAsync(async () =>
    {
        var authors = (await _authors.GetAllAuthorsAsync()).Count();
        await _bank.LoadAsync();
        var questions = _bank.Questions.ToList();

        var finals = _bank.Topics.Count(t => t.Difficulty == TopicDifficulty.Final);
        TopicCount = _bank.Topics.Count;
        TopicKinds = $"раунд {TopicCount - finals} · финал {finals}";
        QuestionCount = questions.Count;
        QuestionLanguages = questions.Count == 0 ? NoQuestions : string.Join(" · ", _bank.Topics.GroupBy(t => t.Lang)
            .Select(g => (Lang: g.Key, Count: g.Sum(t => t.Questions.Count))).Where(l => l.Count > 0).OrderByDescending(l => l.Count).Select(l => $"{l.Lang} {l.Count}"));
        AuthorCount = authors;
        AuthorAverage = questions.Count == 0 || authors == 0 ? NoQuestions
            : $"в среднем {BankCounts.Questions((int)Math.Round(questions.Count / (double)authors, MidpointRounding.AwayFromZero))}";
        IncompleteCount = _bank.Topics.Count(BankCounts.IsIncomplete);
        MostOfOneType = Math.Max(1, questions.CountBy(q => q.Type).Select(t => t.Value).DefaultIfEmpty().Max());
        Types = questions.CountBy(q => q.Type).OrderByDescending(t => t.Value).Select(t => new TypeCount(BankCounts.TypeName(t.Key), t.Value)).ToList();
        PatchedCount = _bank.Patched.Count;
        ShowMedia();
    });

    private void ShowMedia()
    {
        WithoutMedia = _bank.MediaCheckFailed ? "?" : _bank.WithoutMedia?.Count.ToString() ?? "…";
        HasWithoutMedia = _bank.WithoutMedia?.Count > 0;
    }

    [RelayCommand]
    private Task OpenTileAsync(SummaryTile tile) => tile switch
    {
        SummaryTile.Topics => _navigator.OpenAsync(Screen.Topics),
        SummaryTile.Authors => _navigator.OpenAsync(Screen.Authors),
        SummaryTile.Incomplete => _navigator.OpenAsync(Screen.Questions, new QuestionFilter(Incomplete: true)),
        SummaryTile.WithoutMedia => _navigator.OpenAsync(Screen.Questions, new QuestionFilter(WithoutMedia: true)),
        SummaryTile.Similar => _navigator.OpenAsync(Screen.Questions, new QuestionFilter(Similar: true)),
        SummaryTile.Patched => _navigator.OpenAsync(Screen.Questions, new QuestionFilter(Patched: true)),
        _ => _navigator.OpenAsync(Screen.Questions, new QuestionFilter()),
    };
}
