using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.ViewModel;

/// <param name="Rounds">Empty for a final topic.</param>
/// <param name="Levels">Questions of the levels 1–5.</param>
public sealed record TopicRow(int Id, string Name, string Lang, string Kind, string Rounds, IReadOnlyList<int> Levels, int Questions, bool IsIncomplete);

public sealed record KindOption(TopicDifficulty Kind, string Name);

public partial class TopicsViewModel : ScreenViewModel
{
    private readonly BankState _bank;
    private readonly ITopicService _topicService;
    private readonly INavigator _navigator;

    [ObservableProperty]
    private IReadOnlyList<TopicRow> _topics = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelected))]
    private TopicRow? _selected;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    private string _newName = "";

    [ObservableProperty]
    private string _newLang = Language.LangCode_Ru;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNewRounds))]
    private TopicDifficulty _newKind = TopicDifficulty.Round;

    [ObservableProperty]
    private TopicRounds _newRounds;

    /// <summary>The selected topic, as it is being changed.</summary>
    public TopicEditViewModel Edit { get; }

    public bool HasSelected => Selected != null;
    public bool HasNewRounds => NewKind == TopicDifficulty.Round;

    public IReadOnlyList<RoundsOption> RoundsOptions => TopicEditViewModel.AllRounds;

    public IReadOnlyList<string> Languages => Language.SupportedLangs;

    public IReadOnlyList<KindOption> Kinds { get; } = Enum.GetValues<TopicDifficulty>().Select(k => new KindOption(k, BankCounts.KindName(k))).ToList();

    public TopicsViewModel(BankState bank, ITopicService topics, INavigator navigator, ErrorStripViewModel errors) : base(errors)
    {
        (_bank, _topicService, _navigator) = (bank, topics, navigator);
        Edit = new TopicEditViewModel(bank, topics, errors, new TopicHost(NextAsync, async (from, to) =>
        {
            await LoadAsync();
            if (from == to || (Selected != null && Selected.Id != from)) return; // the user is somewhere else by now
            Selected = Topics.FirstOrDefault(t => t.Id == to);
        }));
    }

    public override Task OpenAsync() => RunAsync(LoadAsync);

    private async Task LoadAsync()
    {
        await _bank.LoadAsync();
        var selected = Selected?.Id;
        Topics = _bank.Topics.Select(t => new TopicRow(t.Id, t.Name, t.Lang, BankCounts.KindName(t.Difficulty),
            t.Difficulty == TopicDifficulty.Final ? "" : t.Rounds == TopicRounds.Any ? "любой" : TopicRoundRules.Text(t.Rounds),
            Enumerable.Range(1, BoardRules.LevelsCount).Select(l => t.Questions.Count(q => (int)q.Difficulty == l)).ToList(),
            t.Questions.Count, BankCounts.IsIncomplete(t))).ToList();
        Selected = Topics.FirstOrDefault(t => t.Id == selected);
        Edit.Follow(id => _bank.Topics.FirstOrDefault(t => t.Id == id));
    }

    partial void OnSelectedChanged(TopicRow? value) => Edit.Show(_bank.Topics.FirstOrDefault(t => t.Id == value?.Id));

    private bool CanCreate() => IsName(NewName);

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private Task CreateAsync() => RunAsync(async () =>
    {
        var (name, lang, kind) = (NewName.Trim(), NewLang, NewKind);
        await LoadAsync();
        var named = _bank.Topics.Where(t => SameName(t.Name, name)).ToList();
        if (named.Find(t => t.Lang == lang && t.Difficulty == kind) is { } taken)
        {
            Selected = Topics.First(t => t.Id == taken.Id);
            Errors.Show("Тема уже есть");
            return;
        }
        var created = await _topicService.CreateTopicAsync(name, kind, lang, kind == TopicDifficulty.Final ? TopicRounds.Any : NewRounds);
        await LoadAsync();
        Selected = Topics.FirstOrDefault(t => t.Id == created?.Id);
        NewName = "";
        if (named.Count > 0) Errors.Show($"Тема «{name}» уже есть в другом языке или виде, теперь их две");
    });

    [RelayCommand]
    private Task OpenQuestionsAsync(TopicRow topic) => _navigator.OpenAsync(Screen.Questions, new QuestionFilter(Topic: topic.Name));
}
