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

public sealed record RoundsOption(TopicRounds Rounds, string Name);

public sealed record KindOption(TopicDifficulty Kind, string Name);

public partial class TopicsViewModel(BankState bank, ITopicService topics, INavigator navigator, ErrorStripViewModel errors) : ScreenViewModel(errors)
{
    [ObservableProperty]
    private IReadOnlyList<TopicRow> _topics = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelected), nameof(HasRounds))]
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

    // The selected topic, as it is being changed.
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _editName = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _editLang = Language.LangCode_Ru;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private TopicRounds _editRounds;

    /// <summary>Topics the questions of the selected one can go to.</summary>
    [ObservableProperty]
    private IReadOnlyList<TopicOption> _mergeTargets = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MergeCommand))]
    private TopicOption? _mergeTarget;

    public ConfirmationViewModel Confirmation { get; } = new();

    private BankTopicDto? _shown; // the topic the fields were filled from

    public bool HasSelected => Selected != null;
    /// <summary>A final topic has no rounds.</summary>
    public bool HasRounds => SelectedTopic?.Difficulty == TopicDifficulty.Round;
    public bool HasNewRounds => NewKind == TopicDifficulty.Round;

    private BankTopicDto? SelectedTopic => bank.Topics.FirstOrDefault(t => t.Id == Selected?.Id);

    /// <summary>In the order of the rounds.</summary>
    public IReadOnlyList<RoundsOption> RoundsOptions { get; } = Enum.GetValues<TopicRounds>()
        .Select(r => new RoundsOption(r, r == TopicRounds.Any ? "любой раунд" : $"раунд {TopicRoundRules.Text(r)}"))
        .OrderBy(r => r.Rounds != TopicRounds.Any).ThenBy(r => r.Name, StringComparer.Ordinal).ToList();

    public IReadOnlyList<string> Languages => Language.SupportedLangs;

    public IReadOnlyList<KindOption> Kinds { get; } = Enum.GetValues<TopicDifficulty>().Select(k => new KindOption(k, BankCounts.KindName(k))).ToList();

    public override Task OpenAsync() => RunAsync(LoadAsync);

    private async Task LoadAsync()
    {
        await bank.LoadAsync();
        var selected = Selected?.Id;
        Topics = bank.Topics.Select(t => new TopicRow(t.Id, t.Name, t.Lang, BankCounts.KindName(t.Difficulty),
            t.Difficulty == TopicDifficulty.Final ? "" : t.Rounds == TopicRounds.Any ? "любой" : TopicRoundRules.Text(t.Rounds),
            Enumerable.Range(1, BoardRules.LevelsCount).Select(l => t.Questions.Count(q => (int)q.Difficulty == l)).ToList(),
            t.Questions.Count, BankCounts.IsIncomplete(t))).ToList();
        Selected = Topics.FirstOrDefault(t => t.Id == selected);
    }

    partial void OnSelectedChanged(TopicRow? value)
    {
        Confirmation.Cancel();
        var topic = SelectedTopic;
        // Reading the bank again must not throw away what is being typed.
        if (topic == null || _shown?.Id != topic.Id || (EditName, EditLang, EditRounds) == (_shown.Name, _shown.Lang, _shown.Rounds))
            (EditName, EditLang, EditRounds) = (topic?.Name ?? "", topic?.Lang ?? Language.LangCode_Ru, topic?.Rounds ?? TopicRounds.Any);
        _shown = topic;
        MergeTargets = topic == null ? [] : bank.Topics.Where(t => t.Id != topic.Id && t.Lang == topic.Lang && t.Difficulty == topic.Difficulty)
            .Select(t => new TopicOption(t.Id, t.Name)).ToList();
        MergeTarget = null;
        SaveCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

    private bool CanSave() => SelectedTopic is { } t && IsName(EditName) && (EditName.Trim(), EditLang, EditRounds) != (t.Name, t.Lang, t.Rounds);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task SaveAsync() => RunAsync(async () =>
    {
        await topics.UpdateTopicAsync(Selected!.Id, EditName.Trim(), EditLang, EditRounds);
        _shown = null;
        await LoadAsync();
    });

    private bool CanDelete() => Selected?.Questions == 0;

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete()
    {
        var topic = Selected!;
        if (IsUnsaved()) return;
        Confirmation.Ask($"Удалить тему «{topic.Name}»? В ней нет вопросов.", "Удалить", async () =>
        {
            if (IsUnsaved()) return; // an agent may have written one meanwhile
            await RunAsync(async () =>
            {
                await topics.DeleteTopicAsync(topic.Id);
                await LoadAsync();
            });
        });

        bool IsUnsaved()
        {
            if (bank.UnsavedIn(topic.Id) == 0) return false;
            Errors.Show($"В теме «{topic.Name}» есть вопрос, который не сохранён: сохраните или отмените его на экране «Вопросы»");
            return true;
        }
    }

    private bool CanMerge() => Selected != null && MergeTarget != null;

    [RelayCommand(CanExecute = nameof(CanMerge))]
    private void Merge()
    {
        var (from, into) = (Selected!, MergeTarget!);
        IEnumerable<int> AuthorsOf(int topicId) => bank.Topics.Where(t => t.Id == topicId).SelectMany(t => t.Questions).Select(q => q.AuthorId).Distinct();
        var spoiled = AuthorsOf(from.Id).SelectMany(a => bank.OpenGamesSpoiledBy(a, into.Id)).Concat(AuthorsOf(into.Id).SelectMany(a => bank.OpenGamesSpoiledBy(a, from.Id)))
            .Select(g => $"«{g.Name}»").Distinct().ToList();
        Confirmation.Ask($"Перенести вопросов: {from.Questions} из «{from.Name}» в «{into.Name}» и удалить тему «{from.Name}»? Разделить их обратно можно только по одному вопросу."
            + (spoiled.Count == 0 ? "" : $" На доске {string.Join(", ", spoiled)} в теме окажется вопрос того, кто там играет: тему придётся заменить."),
            "Влить", () => RunAsync(async () =>
            {
                await topics.MergeTopicsAsync(from.Id, into.Id);
                bank.MovedTopic(from.Id, into.Id);
                await LoadAsync();
                bank.MovedTopic(from.Id, into.Id); // what an agent wrote for the old topic while the bank was read
                Selected = Topics.FirstOrDefault(t => t.Id == into.Id);
            }));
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
        var created = await topics.CreateTopicAsync(name, kind, lang, kind == TopicDifficulty.Final ? TopicRounds.Any : NewRounds);
        await LoadAsync();
        Selected = Topics.FirstOrDefault(t => t.Id == created?.Id);
        NewName = "";
        if (named.Count > 0) Errors.Show($"Тема «{name}» уже есть в другом языке или виде, теперь их две");
    });

    [RelayCommand]
    private Task OpenQuestionsAsync(TopicRow topic) => navigator.OpenAsync(Screen.Questions, new QuestionFilter(Topic: topic.Name));
}
