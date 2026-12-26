using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.ViewModel;

/// <param name="Levels">Questions of the levels 1–5.</param>
public sealed record TopicRow(int Id, string Name, string Lang, string Kind, IReadOnlyList<int> Levels, int Questions, bool IsIncomplete);

public sealed record KindOption(TopicDifficulty Kind, string Name);

public partial class TopicsViewModel(BankState bank, ITopicService topics, INavigator navigator, ErrorStripViewModel errors) : ScreenViewModel(errors)
{
    [ObservableProperty]
    private IReadOnlyList<TopicRow> _topics = [];

    [ObservableProperty]
    private TopicRow? _selected;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    private string _newName = "";

    [ObservableProperty]
    private string _newLang = Language.LangCode_Ru;

    [ObservableProperty]
    private TopicDifficulty _newKind = TopicDifficulty.Round;

    public IReadOnlyList<string> Languages => Language.SupportedLangs;

    public IReadOnlyList<KindOption> Kinds { get; } = Enum.GetValues<TopicDifficulty>().Select(k => new KindOption(k, BankCounts.KindName(k))).ToList();

    public override Task OpenAsync() => RunAsync(LoadAsync);

    private async Task LoadAsync()
    {
        await bank.LoadAsync();
        var selected = Selected?.Id;
        Topics = bank.Topics.Select(t => new TopicRow(t.Id, t.Name, t.Lang, BankCounts.KindName(t.Difficulty),
            Enumerable.Range(1, BoardRules.LevelsCount).Select(l => t.Questions.Count(q => (int)q.Difficulty == l)).ToList(),
            t.Questions.Count, BankCounts.IsIncomplete(t))).ToList();
        Selected = Topics.FirstOrDefault(t => t.Id == selected);
    }

    private bool CanCreate() => IsName(NewName);

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private Task CreateAsync() => RunAsync(async () =>
    {
        var (name, lang, kind) = (NewName.Trim(), NewLang, NewKind);
        await LoadAsync();
        var named = bank.Topics.Where(t => SameName(t.Name, name)).ToList();
        if (named.Find(t => t.Lang == lang && t.Difficulty == kind) is { } taken)
        {
            Selected = Topics.First(t => t.Id == taken.Id);
            Errors.Show("Тема уже есть");
            return;
        }
        var created = await topics.CreateTopicAsync(name, kind, lang);
        await LoadAsync();
        Selected = Topics.FirstOrDefault(t => t.Id == created?.Id);
        NewName = "";
        if (named.Count > 0) Errors.Show($"Тема «{name}» уже есть в другом языке или виде, теперь их две");
    });

    [RelayCommand]
    private Task OpenQuestionsAsync(TopicRow topic) => navigator.OpenAsync(Screen.Questions, new QuestionFilter(Topic: topic.Name));
}
